using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>Las unidades apartadas de un carrito y cuándo dejan de estarlo.</summary>
internal sealed record Reservation(int Id, DateTime ExpiresAt);

/// <summary>Lo que el carrito pide de una variante que guarda existencias.</summary>
internal sealed record WantedUnits(int HolderId, int Units);

/// <summary>
/// Aparta las unidades de un carrito en una sola transacción: o se apartan las unidades de cada línea o no se aparta ninguna. Bloquea primero el carrito y
/// después las variantes en orden ascendente, como los procedimientos que siguen en la base, para que nadie se espere en círculo.
/// </summary>
internal sealed class ReservationWriter(CartDbContext database)
{
    public Task<Result<Reservation>> ReserveAsync(int userId, int cartId, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            var configured = (await database.Database.SqlQuery<string>(
                    $"SELECT SettingValue AS Value FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes'")
                .ToListAsync(cancel)).SingleOrDefault();
            if (!int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) || minutes <= 0)
            {
                return Result.Failure<Reservation>(CheckoutRules.WindowNotConfigured);
            }

            await using var transaction = await database.Database.BeginTransactionAsync(cancel);

            // El bloqueo del carrito serializa las solicitudes del mismo carrito (doble clic, reintento) y los cambios a sus líneas
            var locked = await database.Database.SqlQuery<int>($"""
                SELECT IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE IDCart = {cartId} AND IDUser = {userId} AND Status = N'Active'
                """).ToListAsync(cancel);
            if (locked.Count == 0)
            {
                return Result.Failure<Reservation>(CartRules.CartNotFound);
            }

            // Un invitado no puede reservar personalización ni productos por encargo, aunque el producto haya pasado a pedirse con
            // anticipación después de que lo agregó al carrito
            var forbidden = await database.Database.SqlQuery<int>($"""
                SELECT TOP (1) 1 AS Value FROM dbo.CartItems AS ci
                JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
                JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
                JOIN dbo.Users AS u ON u.IDUser = {userId}
                WHERE ci.IDCart = {cartId} AND u.IsGuest = 1 AND (ci.Inscription IS NOT NULL OR p.LeadTimeDays > 0)
                """).ToListAsync(cancel);
            if (forbidden.Count > 0)
            {
                return Result.Failure<Reservation>(CheckoutRules.GuestNeedsAccount);
            }

            var wanted = await database.Database.SqlQuery<WantedUnits>($"""
                SELECT v.IDStockHolder AS HolderId, SUM(ci.Quantity * v.UnitsPerPack) AS Units
                FROM dbo.CartItems AS ci JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
                WHERE ci.IDCart = {cartId} GROUP BY v.IDStockHolder
                """).ToListAsync(cancel);
            if (wanted.Count == 0)
            {
                return Result.Failure<Reservation>(CartRules.CartEmpty);
            }

            await LockHoldersAsync(cartId, wanted, cancel);

            // Una reserva anterior del mismo carrito (un reintento) se libera dentro de esta transacción
            await database.ReleaseReservationAsync(cartId, cancel);

            var inactive = await database.Database.SqlQuery<int>($"""
                SELECT TOP (1) 1 AS Value FROM dbo.CartItems AS ci JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
                WHERE ci.IDCart = {cartId} AND v.IsActive = 0
                """).ToListAsync(cancel);
            if (inactive.Count > 0)
            {
                return Result.Failure<Reservation>(CheckoutRules.SoldOut);
            }

            // El UPDATE va a cada fila por su llave (INNER LOOP JOIN y FORCESEEK): con la tabla pequeña, SQL Server prefería recorrerla
            // pidiendo bloqueo sobre filas de otros carritos y las compras se esperaban en círculo
            // Un solo UPDATE condicional para todas las variantes, ya bloqueadas: la que no alcanza queda fuera y la cuenta no cuadra.
            // Salir sin confirmar la transacción deshace también lo que sí se apartó
            var units = JsonSerializer.Serialize(wanted);
            var held = await database.Database.ExecuteSqlAsync($"""
                UPDATE v SET ReservedStock = v.ReservedStock + w.Units
                FROM OPENJSON({units}) WITH (HolderId INT, Units INT) AS w
                INNER LOOP JOIN dbo.Variants AS v WITH (FORCESEEK, UPDLOCK, ROWLOCK) ON v.IDVariant = w.HolderId
                WHERE v.OnHandStock - v.ReservedStock >= w.Units
                """, cancel);
            if (held < wanted.Count)
            {
                return Result.Failure<Reservation>(CheckoutRules.SoldOut);
            }

            var expiresAt = now.AddMinutes(minutes);
            var id = (await database.Database.SqlQuery<int>($"""
                INSERT INTO dbo.Reservations (IDCart, IDUser, Status, CreatedAt, ExpiresAt) VALUES ({cartId}, {userId}, N'Active', {now}, {expiresAt});
                SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
                """).ToListAsync(cancel))[0];
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.ReservationLines (IDReservation, IDVariant, Quantity)
                SELECT {id}, IDVariant, Quantity FROM dbo.CartItems WHERE IDCart = {cartId}
                """, cancel);

            await transaction.CommitAsync(cancel);
            return Result.Success(new Reservation(id, expiresAt));
        }, cancellationToken);

    // Las variantes que guardan la existencia de lo que se pide y de la reserva anterior, que puede incluir algo que ya no está
    private async Task LockHoldersAsync(int cartId, IReadOnlyList<WantedUnits> wanted, CancellationToken cancellationToken)
    {
        var previous = await database.ReservedHoldersAsync(cartId, cancellationToken);
        await database.LockHoldersAsync(wanted.Select(item => item.HolderId).Union(previous), cancellationToken);
    }
}
