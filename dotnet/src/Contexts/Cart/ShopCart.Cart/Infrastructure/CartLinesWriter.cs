using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>
/// Los cambios a las líneas del carrito y la fusión del carrito del visitante. Cada uno es una transacción que bloquea el carrito, como los
/// procedimientos que reemplaza. La reserva de existencias que se vuelve vieja al cambiar el carrito la libera <c>SP_Inventory_ReleaseCartReservation</c>,
/// porque la aplicación no puede escribir lo apartado.
/// </summary>
internal sealed class CartLinesWriter(CartDbContext database, CartReader reader)
{
    /// <summary>Pone la cantidad de una variante en el carrito del dueño, creándolo si hace falta. La cantidad es absoluta: repetirla no cambia nada.</summary>
    public Task<Result<int>> SetItemAsync(CartOwner owner, int variantId, int quantity, string? inscription, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);

            // La personalización y los productos por encargo requieren una cuenta real: un visitante o una cuenta de invitado no pueden pedirlos
            var info = (await database.Database.SqlQuery<VariantInfo>($"""
                SELECT CAST(CASE WHEN v.IsActive = 1 AND p.IsActive = 1 THEN 1 ELSE 0 END AS BIT) AS IsAvailable, CAST(p.LeadTimeDays AS INT) AS LeadTimeDays
                FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
                WHERE v.IDVariant = {variantId}
                """).ToListAsync(cancel)).SingleOrDefault();
            var realAccount = owner is CartOwner.Account account && !await reader.IsGuestAccountAsync(account.UserId, cancel);
            if (!realAccount && inscription is not null)
            {
                return Result.Failure<int>(CartRules.PersonalisationNeedsAccount);
            }

            if (!realAccount && info is { LeadTimeDays: > 0 })
            {
                return Result.Failure<int>(CartRules.MadeToOrderNeedsAccount);
            }

            if (info is null)
            {
                return Result.Failure<int>(CartRules.VariantNotFound);
            }

            if (!info.IsAvailable)
            {
                return Result.Failure<int>(CartRules.VariantUnavailable);
            }

            var cartId = await ActiveCartAsync(owner, cancel);

            // Se comprueba antes de crear el carrito, para que un rechazo no deje un carrito vacío; la reserva del cobro es la garantía final
            var stock = await StockOfVariantAsync(cartId, variantId, cancel);
            if (quantity > stock.Available)
            {
                return Result.Failure<int>(CartRules.InsufficientStock(stock.Available));
            }

            if (cartId is null)
            {
                // Dos solicitudes que crean el primer carrito a la vez chocarían con el índice único: un bloqueo de aplicación las serializa
                var resource = owner is CartOwner.Account a ? $"Cart:User:{a.UserId}" : $"Cart:Guest:{((CartOwner.Visitor)owner).Token:D}";
                var lockResult = (await database.Database.SqlQuery<int>($"""
                    DECLARE @result INT;
                    EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
                    SELECT @result AS Value;
                    """).ToListAsync(cancel)).Single();
                if (lockResult < 0)
                {
                    return Result.Failure<int>(CartRules.CartBeingCreated);
                }

                cartId = await ActiveCartAsync(owner, cancel) ?? await CreateCartAsync(owner, now, cancel);
            }

            // El mismo bloqueo de fila del carrito que toma SP_Inventory_ReserveStock: editar las líneas y reservar no se cruzan
            await database.Database.SqlQuery<int>($"SELECT IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE IDCart = {cartId}").ToListAsync(cancel);

            var changed = await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.CartItems SET Quantity = {quantity}, Inscription = {inscription} WHERE IDCart = {cartId} AND IDVariant = {variantId}
                """, cancel);
            if (changed == 0)
            {
                await database.Database.ExecuteSqlAsync($"""
                    INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity, Inscription) VALUES ({cartId}, {variantId}, {quantity}, {inscription})
                    """, cancel);
            }

            await TouchAsync(cartId.Value, now, cancel);
            await ReleaseReservationAsync(owner, cartId.Value, cancel);
            await transaction.CommitAsync(cancel);
            return Result.Success(cartId.Value);
        }, cancellationToken);

    /// <summary>Quita una variante del carrito del dueño. Quitar algo que no está, o de un carrito que no existe, deja el mismo estado final.</summary>
    public Task RemoveItemAsync(CartOwner owner, int variantId, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var cartId = await LockedActiveCartAsync(owner, cancel);
            if (cartId is not null
                && await database.Database.ExecuteSqlAsync($"DELETE FROM dbo.CartItems WHERE IDCart = {cartId} AND IDVariant = {variantId}", cancel) > 0)
            {
                await TouchAsync(cartId.Value, now, cancel);
                await ReleaseReservationAsync(owner, cartId.Value, cancel);
            }

            await transaction.CommitAsync(cancel);
        }, cancellationToken);

    /// <summary>
    /// Al iniciar sesión el carrito del visitante pasa a la cuenta. Con la existencia que haya: nunca falla por falta de ella. Repetirlo no cambia nada.
    /// </summary>
    public Task MergeAsync(int userId, Guid token, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var guestCart = (await database.Database.SqlQuery<int>($"SELECT IDCart AS Value FROM dbo.Carts WHERE GuestToken = {token} AND Status = N'Active'").ToListAsync(cancel))
                .Select(id => (int?)id).SingleOrDefault();
            var userCart = await ActiveCartAsync(new CartOwner.Account(userId), cancel);

            if (guestCart is { } guestId && userCart is null)
            {
                // El cliente aún no tenía carrito: el del visitante pasa a ser suyo, con su token retirado
                await Lock(guestId, cancel);
                await database.Database.ExecuteSqlAsync($"UPDATE dbo.Carts SET IDUser = {userId}, GuestToken = NULL, LastActivityAt = {now} WHERE IDCart = {guestId}", cancel);
                var lines = await LinesAsync(guestId, cancel);
                var stock = await StockOfLinesAsync(guestId, cancel);
                foreach (var (variantId, quantity) in CartMerge.Adopt(lines, id => stock[id].Available))
                {
                    if (quantity is null)
                    {
                        await database.Database.ExecuteSqlAsync($"DELETE FROM dbo.CartItems WHERE IDCart = {guestId} AND IDVariant = {variantId}", cancel);
                    }
                    else if (quantity != lines.Single(line => line.VariantId == variantId).Quantity)
                    {
                        await database.Database.ExecuteSqlAsync($"UPDATE dbo.CartItems SET Quantity = {quantity} WHERE IDCart = {guestId} AND IDVariant = {variantId}", cancel);
                    }
                }
            }
            else if (guestCart is { } guest && userCart is { } customer)
            {
                // Los dos carritos se bloquean en orden de identificador: dos fusiones cruzadas no pueden esperarse en círculo
                await Lock(Math.Min(guest, customer), cancel);
                await Lock(Math.Max(guest, customer), cancel);
                var guestLines = await LinesAsync(guest, cancel);
                var customerLines = await LinesAsync(customer, cancel);
                // La existencia de lo que trae el visitante, vista desde el carrito del cliente (su reserva cuenta como suya)
                var stock = (await StockAsync(guest, null, customer, cancel)).ToDictionary(row => row.VariantId, row => row.Stock);
                var (updated, added) = CartMerge.Combine(customerLines, guestLines, id => stock[id].Available);
                foreach (var line in updated)
                {
                    await database.Database.ExecuteSqlAsync($"""
                        UPDATE dbo.CartItems SET Quantity = {line.Quantity}, Inscription = {line.Inscription} WHERE IDCart = {customer} AND IDVariant = {line.VariantId}
                        """, cancel);
                }

                foreach (var line in added)
                {
                    await database.Database.ExecuteSqlAsync($"""
                        INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity, Inscription) VALUES ({customer}, {line.VariantId}, {line.Quantity}, {line.Inscription})
                        """, cancel);
                }

                // El carrito del visitante se descarta, no se borra: conserva su token, así que ese token ya no se puede reutilizar
                await database.Database.ExecuteSqlAsync($"DELETE FROM dbo.CartItems WHERE IDCart = {guest}", cancel);
                await database.Database.ExecuteSqlAsync($"UPDATE dbo.Carts SET Status = N'Discarded', LastActivityAt = {now} WHERE IDCart = {guest}", cancel);
                await TouchAsync(customer, now, cancel);
                await ReleaseReservationAsync(new CartOwner.Account(userId), customer, cancel);
            }

            await transaction.CommitAsync(cancel);
        }, cancellationToken);

    private async Task<int?> ActiveCartAsync(CartOwner owner, CancellationToken cancellationToken) =>
        (await reader.FindAsync(owner, cancellationToken))?.Id;

    private async Task<int?> LockedActiveCartAsync(CartOwner owner, CancellationToken cancellationToken)
    {
        var rows = owner switch
        {
            CartOwner.Account account => await database.Database.SqlQuery<int>($"""
                SELECT TOP (1) IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE Status = N'Active' AND IDUser = {account.UserId}
                """).ToListAsync(cancellationToken),
            CartOwner.Visitor visitor => await database.Database.SqlQuery<int>($"""
                SELECT TOP (1) IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE Status = N'Active' AND IDUser IS NULL AND GuestToken = {visitor.Token}
                """).ToListAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(owner)),
        };
        return rows.Select(id => (int?)id).SingleOrDefault();
    }

    private async Task<int> CreateCartAsync(CartOwner owner, DateTime now, CancellationToken cancellationToken)
    {
        var (userId, token) = owner is CartOwner.Account account ? ((int?)account.UserId, (Guid?)null) : (null, ((CartOwner.Visitor)owner).Token);
        return (await database.Database.SqlQuery<int>($"""
            INSERT INTO dbo.Carts (IDUser, GuestToken, Status, CreatedAt, LastActivityAt) VALUES ({userId}, {token}, N'Active', {now}, {now});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
            """).ToListAsync(cancellationToken)).Single();
    }

    private Task<int> Lock(int cartId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<int>($"SELECT IDCart AS Value FROM dbo.Carts WITH (UPDLOCK, ROWLOCK) WHERE IDCart = {cartId}").CountAsync(cancellationToken);

    private Task<int> TouchAsync(int cartId, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"UPDATE dbo.Carts SET LastActivityAt = {now} WHERE IDCart = {cartId}", cancellationToken);

    /// <summary>Una reserva activa describe el carrito tal como estaba: al cambiarlo deja de valer y se libera. Solo una cuenta puede tenerla.</summary>
    private async Task ReleaseReservationAsync(CartOwner owner, int cartId, CancellationToken cancellationToken)
    {
        if (owner is CartOwner.Account account)
        {
            await database.Database.ExecuteSqlAsync($"EXEC dbo.SP_Inventory_ReleaseCartReservation @IDUser = {account.UserId}, @IDCart = {cartId}", cancellationToken);
        }
    }

    private async Task<IReadOnlyList<MergeLine>> LinesAsync(int cartId, CancellationToken cancellationToken) =>
        await database.Database.SqlQuery<MergeLine>($"""
            SELECT IDVariant AS VariantId, Quantity, Inscription FROM dbo.CartItems WHERE IDCart = {cartId} ORDER BY IDCartItem
            """).ToListAsync(cancellationToken);

    /// <summary>La existencia de las variantes de las líneas de un carrito, vista desde ese mismo carrito.</summary>
    private async Task<Dictionary<int, CartStock>> StockOfLinesAsync(int cartId, CancellationToken cancellationToken) =>
        (await StockAsync(cartId, null, cartId, cancellationToken)).ToDictionary(row => row.VariantId, row => row.Stock);

    /// <summary>
    /// La existencia de una variante vista desde un carrito (<c>null</c> si todavía no existe, y entonces no suma ninguna reserva).
    /// </summary>
    private async Task<CartStock> StockOfVariantAsync(int? cartId, int variantId, CancellationToken cancellationToken) =>
        (await StockAsync(null, variantId, cartId, cancellationToken)).Single().Stock;

    private async Task<List<(int VariantId, CartStock Stock)>> StockAsync(int? linesOfCart, int? variantId, int? reservedBy, CancellationToken cancellationToken)
    {
        var rows = await database.Database.SqlQuery<StockRow>($"""
            SELECT v.IDVariant AS VariantId, h.OnHandStock - h.ReservedStock AS FreeUnits,
                   CAST(ISNULL((
                     SELECT SUM(rl.Quantity * rv.UnitsPerPack)
                     FROM dbo.Reservations AS r
                     JOIN dbo.ReservationLines AS rl ON rl.IDReservation = r.IDReservation
                     JOIN dbo.Variants AS rv ON rv.IDVariant = rl.IDVariant
                     WHERE r.IDCart = {reservedBy} AND r.Status = N'Active' AND rv.IDStockHolder = h.IDVariant), 0) AS INT) AS OwnReservedUnits,
                   v.UnitsPerPack
            FROM dbo.Variants AS v JOIN dbo.Variants AS h ON h.IDVariant = v.IDStockHolder
            WHERE v.IDVariant = {variantId} OR v.IDVariant IN (SELECT IDVariant FROM dbo.CartItems WHERE IDCart = {linesOfCart})
            """).ToListAsync(cancellationToken);
        return [.. rows.Select(row => (row.VariantId, new CartStock(row.FreeUnits, row.OwnReservedUnits, row.UnitsPerPack)))];
    }
}
