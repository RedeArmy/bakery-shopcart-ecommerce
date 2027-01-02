using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace ShopCart.Cart.Infrastructure;

/// <summary>
/// Libera la reserva activa de un carrito dentro de la transacción de quien llama, que ya comprobó que el carrito es suyo y bloqueó su fila.
/// </summary>
internal static class ReservationRelease
{
    public static async Task ReleaseReservationAsync(this CartDbContext database, int cartId, CancellationToken cancellationToken)
    {
        // Las variantes se bloquean en orden ascendente, como al reservar, para que nadie se espere en círculo
        var holders = await database.ReservedHoldersAsync(cartId, cancellationToken);
        await database.LockHoldersAsync(holders, cancellationToken);

        // Por el índice del carrito: recorrer la tabla o las reservas activas pide bloqueo sobre reservas de otros carritos y las compras se esperan en círculo.
        // Se reclama con un único UPDATE: la tarea de vencimiento libera sin bloquear el carrito, y así las unidades no vuelven dos veces.
        // Una reserva ligada a un pedido no se toca: la conserva el pedido
        await database.Database.ExecuteSqlAsync($"""
            DECLARE @Released TABLE (IDReservation INT PRIMARY KEY);

            UPDATE r SET Status = N'Released'
            OUTPUT inserted.IDReservation INTO @Released
            FROM dbo.Reservations AS r WITH (INDEX(IX_Reservations_Cart), FORCESEEK)
            WHERE r.IDCart = {cartId} AND r.IDOrder IS NULL AND r.Status = N'Active';

            UPDATE v SET ReservedStock = v.ReservedStock - l.Units
            FROM (
              SELECT sv.IDStockHolder, Units = SUM(rl.Quantity * sv.UnitsPerPack)
              FROM dbo.ReservationLines AS rl
              JOIN @Released AS r ON r.IDReservation = rl.IDReservation
              JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
              GROUP BY sv.IDStockHolder
            ) AS l
            INNER LOOP JOIN dbo.Variants AS v WITH (FORCESEEK, UPDLOCK, ROWLOCK) ON v.IDVariant = l.IDStockHolder;
            """, cancellationToken);
    }

    // Cada lote en su transacción: un atraso grande no retiene las filas de existencias mientras se resuelve entero
    private const int ExpiryBatch = 200;
    private const int MaximumBatches = 50;

    /// <summary>Vence por lotes las reservas sin pedido cuyo plazo pasó. Devuelve cuántas; lo que no quepa, en la vuelta siguiente.</summary>
    public static async Task<int> ReleaseExpiredReservationsAsync(this CartDbContext database, DateTime now, CancellationToken cancellationToken)
    {
        var total = 0;
        for (var batch = 0; batch < MaximumBatches; batch++)
        {
            var (found, released) = await database.ReleaseExpiredBatchAsync(now, cancellationToken);
            total += released;
            if (found < ExpiryBatch)
            {
                break;
            }
        }

        return total;
    }

    private static Task<(int Found, int Released)> ReleaseExpiredBatchAsync(this CartDbContext database, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var due = await database.Database.SqlQuery<int>($"""
                SELECT TOP ({ExpiryBatch}) IDReservation AS Value
                FROM dbo.Reservations
                WHERE Status = N'Active' AND IDOrder IS NULL AND ExpiresAt <= {now}
                ORDER BY ExpiresAt, IDReservation
                """).ToListAsync(cancel);
            if (due.Count == 0)
            {
                return (0, 0);
            }

            var ids = JsonSerializer.Serialize(due);
            var holders = await database.Database.SqlQuery<int>($"""
                SELECT DISTINCT v.IDStockHolder AS Value
                FROM dbo.ReservationLines AS rl
                JOIN dbo.Variants AS v ON v.IDVariant = rl.IDVariant
                WHERE rl.IDReservation IN (SELECT CAST(value AS INT) FROM OPENJSON({ids}))
                """).ToListAsync(cancel);
            await database.LockHoldersAsync(holders, cancel);

            // Se reclaman con un único UPDATE, así las unidades no vuelven dos veces
            var released = (await database.Database.SqlQuery<int>($"""
                SET NOCOUNT ON;
                DECLARE @Expired TABLE (IDReservation INT PRIMARY KEY);

                UPDATE r SET Status = N'Expired'
                OUTPUT inserted.IDReservation INTO @Expired
                FROM OPENJSON({ids}) AS due
                INNER LOOP JOIN dbo.Reservations AS r WITH (FORCESEEK(PK_Reservations(IDReservation))) ON r.IDReservation = CAST(due.value AS INT)
                WHERE r.Status = N'Active' AND r.IDOrder IS NULL AND r.ExpiresAt <= {now};

                UPDATE v SET ReservedStock = v.ReservedStock - l.Units
                FROM (
                  SELECT sv.IDStockHolder, Units = SUM(rl.Quantity * sv.UnitsPerPack)
                  FROM dbo.ReservationLines AS rl
                  JOIN @Expired AS e ON e.IDReservation = rl.IDReservation
                  JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
                  GROUP BY sv.IDStockHolder
                ) AS l
                INNER LOOP JOIN dbo.Variants AS v WITH (FORCESEEK, UPDLOCK, ROWLOCK) ON v.IDVariant = l.IDStockHolder;

                SELECT COUNT(*) AS Value FROM @Expired;
                """).ToListAsync(cancel))[0];

            await transaction.CommitAsync(cancel);
            return (due.Count, released);
        }, cancellationToken);

    /// <summary>Las variantes que guardan la existencia de lo que el carrito tiene apartado sin pedido.</summary>
    public static Task<List<int>> ReservedHoldersAsync(this CartDbContext database, int cartId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<int>($"""
            SELECT DISTINCT v.IDStockHolder AS Value
            FROM dbo.Reservations AS r
            JOIN dbo.ReservationLines AS rl ON rl.IDReservation = r.IDReservation
            JOIN dbo.Variants AS v ON v.IDVariant = rl.IDVariant
            WHERE r.IDCart = {cartId} AND r.IDOrder IS NULL AND r.Status = N'Active'
            """).ToListAsync(cancellationToken);

    /// <summary>
    /// Bloquea las variantes una a una y en orden ascendente, en un solo viaje a la base. El recorrido es explícito porque una sola
    /// consulta sobre varias filas no asegura en qué orden las bloquea.
    /// </summary>
    public static Task LockHoldersAsync(this CartDbContext database, IEnumerable<int> holderIds, CancellationToken cancellationToken)
    {
        var ids = JsonSerializer.Serialize(holderIds);
        return database.Database.ExecuteSqlAsync($"""
            DECLARE @Holder INT, @Locked INT;
            SELECT @Holder = MIN(CAST(value AS INT)) FROM OPENJSON({ids});
            WHILE @Holder IS NOT NULL
            BEGIN
              SELECT @Locked = IDVariant FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = @Holder;
              SELECT @Holder = MIN(CAST(value AS INT)) FROM OPENJSON({ids}) WHERE CAST(value AS INT) > @Holder;
            END
            """, cancellationToken);
    }
}
