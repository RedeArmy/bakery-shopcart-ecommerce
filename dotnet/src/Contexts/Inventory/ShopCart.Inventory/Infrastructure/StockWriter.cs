using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopCart.Inventory.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Inventory.Infrastructure;

/// <summary>Lo que comparten las dos formas de mover existencias: el bloqueo, el movimiento y la bitácora, en una transacción.</summary>
internal sealed class StockWriter(InventoryDbContext database, IClock clock)
{
    private static readonly AuditSubject Stock = new("Stock", "Variant");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsStaffAsync(actor, InventoryRules.NotStaff, change, cancellationToken);

    /// <summary>
    /// Bloquea la fila que tiene las existencias de la variante (la suya, o la del envase con el que las comparte). Es la misma fila
    /// que bloquea una reserva, así que un ajuste y una reserva de la misma variante se hacen uno después del otro.
    /// </summary>
    public async Task<StockRow?> LockHolderAsync(int variantId, CancellationToken cancellationToken)
    {
        var holder = await database.Stock
            .Where(row => row.Id == variantId)
            .Select(row => (int?)row.StockHolderId)
            .SingleOrDefaultAsync(cancellationToken);
        if (holder is not { } id)
        {
            return null;
        }

        return (await database.Stock
                .FromSql($"SELECT IDVariant, IDStockHolder, OnHandStock, ReservedStock FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {id}")
                .ToListAsync(cancellationToken))
            .SingleOrDefault();
    }

    /// <summary>Deja las existencias en <paramref name="onHand"/> y lo anota en el libro y en la bitácora.</summary>
    public async Task<MovementRow> MoveAsync(
        StockRow holder, int onHand, byte type, string reason, int actor, CancellationToken cancellationToken)
    {
        await database.Stock.Where(row => row.Id == holder.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.OnHand, onHand), cancellationToken);
        var movement = new MovementRow
        {
            VariantId = holder.Id,
            TypeId = type,
            Quantity = onHand - holder.OnHand,
            ResultingBalance = onHand,
            Reason = reason,
            UserId = actor,
            CreatedAt = clock.UtcNow.UtcDateTime,
        };
        database.Movements.Add(movement);
        database.Record(actor, Stock, holder.Id, "Update", new { OnHandStock = holder.OnHand }, new { OnHandStock = onHand });
        await database.SaveChangesAsync(cancellationToken);
        return movement;
    }

    public static string Identifier(MovementRow movement) => movement.Id.ToString(CultureInfo.InvariantCulture);
}
