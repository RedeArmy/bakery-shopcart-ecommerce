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
        foreach (var holder in holders.Order())
        {
            await database.LockHolderAsync(holder, cancellationToken);
        }

        // Se reclama con un único UPDATE: la tarea de vencimiento libera sin bloquear el carrito, y así las unidades no vuelven dos veces.
        // Una reserva ligada a un pedido no se toca: la conserva el pedido
        await database.Database.ExecuteSqlAsync($"""
            DECLARE @Released TABLE (IDReservation INT PRIMARY KEY);

            UPDATE dbo.Reservations SET Status = N'Released'
            OUTPUT inserted.IDReservation INTO @Released
            WHERE IDCart = {cartId} AND IDOrder IS NULL AND Status = N'Active';

            UPDATE v SET ReservedStock = v.ReservedStock - l.Units
            FROM dbo.Variants AS v WITH (UPDLOCK, ROWLOCK)
            JOIN (
              SELECT sv.IDStockHolder, Units = SUM(rl.Quantity * sv.UnitsPerPack)
              FROM dbo.ReservationLines AS rl
              JOIN @Released AS r ON r.IDReservation = rl.IDReservation
              JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
              GROUP BY sv.IDStockHolder
            ) AS l ON l.IDStockHolder = v.IDVariant;
            """, cancellationToken);
    }

    /// <summary>Vence las reservas sin pedido cuyo plazo pasó. Devuelve cuántas.</summary>
    public static Task<int> ReleaseExpiredReservationsAsync(this CartDbContext database, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var holders = await database.Database.SqlQuery<int>($"""
                SELECT DISTINCT v.IDStockHolder AS Value
                FROM dbo.Reservations AS r
                JOIN dbo.ReservationLines AS rl ON rl.IDReservation = r.IDReservation
                JOIN dbo.Variants AS v ON v.IDVariant = rl.IDVariant
                WHERE r.Status = N'Active' AND r.IDOrder IS NULL AND r.ExpiresAt <= {now}
                """).ToListAsync(cancel);
            foreach (var holder in holders.Order())
            {
                await database.LockHolderAsync(holder, cancel);
            }

            // Se reclaman con un único UPDATE, así las unidades no vuelven dos veces
            var released = (await database.Database.SqlQuery<int>($"""
                SET NOCOUNT ON;
                DECLARE @Expired TABLE (IDReservation INT PRIMARY KEY);

                UPDATE dbo.Reservations SET Status = N'Expired'
                OUTPUT inserted.IDReservation INTO @Expired
                WHERE Status = N'Active' AND IDOrder IS NULL AND ExpiresAt <= {now};

                UPDATE v SET ReservedStock = v.ReservedStock - l.Units
                FROM dbo.Variants AS v WITH (UPDLOCK, ROWLOCK)
                JOIN (
                  SELECT sv.IDStockHolder, Units = SUM(rl.Quantity * sv.UnitsPerPack)
                  FROM dbo.ReservationLines AS rl
                  JOIN @Expired AS e ON e.IDReservation = rl.IDReservation
                  JOIN dbo.Variants AS sv ON sv.IDVariant = rl.IDVariant
                  GROUP BY sv.IDStockHolder
                ) AS l ON l.IDStockHolder = v.IDVariant;

                SELECT COUNT(*) AS Value FROM @Expired;
                """).ToListAsync(cancel))[0];

            await transaction.CommitAsync(cancel);
            return released;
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

    public static Task LockHolderAsync(this CartDbContext database, int holderId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<int>($"SELECT IDVariant AS Value FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {holderId}")
            .ToListAsync(cancellationToken);
}
