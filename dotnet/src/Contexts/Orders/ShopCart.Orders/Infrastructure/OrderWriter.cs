using Microsoft.EntityFrameworkCore;
using ShopCart.Orders.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Orders.Infrastructure;

/// <summary>El pedido tal como está mientras se le tiene bloqueado.</summary>
internal sealed record LockedOrder(int UserId, byte StatusId, string FulfilmentType, string OrderNumber);

/// <summary>Las unidades de un pedido que vuelven a la fila que guarda las existencias.</summary>
internal sealed record HeldUnits(int HolderId, int Units);

/// <summary>
/// Lo que comparten el cambio de estado y la cancelación: la transacción, el bloqueo del pedido, el historial y la bitácora. El
/// orden de los bloqueos (pedido, pago, variantes en orden ascendente) es el de los procedimientos que siguen en la base, para que
/// nadie se espere en círculo.
/// </summary>
internal sealed class OrderWriter(OrderWritesDbContext database, IClock clock)
{
    // Tipo 4 de la semilla: entrada por devolución o cancelación
    private const byte ReturnMovement = 4;

    private static readonly AuditSubject Orders = new("Orders", "Order");

    public DateTime Now => clock.UtcNow.UtcDateTime;

    /// <summary>Ejecuta el cambio en una transacción, que solo se confirma si termina bien. El rol es nulo si la cuenta no está activa.</summary>
    public Task<Result<T>> RunAsync<T>(int actor, Func<byte?, CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(token);
            var role = await database.Set<ActorRow>()
                .Where(user => user.Id == actor && user.IsActive)
                .Select(user => (byte?)user.RoleId)
                .FirstOrDefaultAsync(token);

            var result = await change(role, token);
            if (result.IsSuccess)
            {
                await database.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }

            return result;
        }, cancellationToken);

    /// <summary>Bloquea el pedido: el segundo que llega ve el estado ya cambiado y su paso deja de ser válido.</summary>
    public async Task<LockedOrder?> LockAsync(int orderId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<LockedOrder>($"""
            SELECT IDUser AS UserId, IDOrderStatus AS StatusId, FulfilmentType, OrderNumber
            FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {orderId}
            """).ToListAsync(cancellationToken)).SingleOrDefault();

    /// <summary>Cambia el estado y deja el paso en el historial y en la bitácora.</summary>
    public async Task MoveAsync(int orderId, byte from, byte to, int actor, string? comment, DateTime now, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Orders SET IDOrderStatus = {to} WHERE IDOrder = {orderId}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt, Comment)
            VALUES ({orderId}, {from}, {to}, {actor}, {now}, {comment})
            """, cancellationToken);
        database.Record(actor, Orders, orderId, "StatusChange", new { IDOrderStatus = from }, new { IDOrderStatus = to });
    }

    /// <summary>
    /// Cancela un pedido que no se ha pagado con <c>SP_Orders_CancelPending</c>, que también usan los pagos y sigue en la base: libera
    /// la reserva, anula el cupón y cierra los pagos abiertos, dentro de esta misma transacción.
    /// </summary>
    public Task CancelPendingAsync(int orderId, string reason, string source, int actor, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"""
            EXEC dbo.SP_Orders_CancelPending @IDOrder = {orderId}, @OpenPaymentStatus = 8, @Reason = {reason}, @Source = {source},
                 @IDUser = {actor}, @Now = {now}
            """, cancellationToken);

    /// <summary>Bloquea el pago aprobado, que es el que se reembolsa.</summary>
    public async Task<int?> LockApprovedPaymentAsync(int orderId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"""
            SELECT IDPayment AS Value FROM dbo.Payments WITH (UPDLOCK, ROWLOCK, INDEX(IX_Payments_Order))
            WHERE IDOrder = {orderId} AND IDPaymentStatus = 3
            """).ToListAsync(cancellationToken)).Cast<int?>().FirstOrDefault();

    /// <summary>Devuelve todas las unidades de un pedido cancelado a la existencia física.</summary>
    public async Task RestockOrderAsync(int orderId, string orderNumber, int actor, DateTime now, CancellationToken cancellationToken)
    {
        var held = await database.Database.SqlQuery<HeldUnits>($"""
            SELECT v.IDStockHolder AS HolderId, SUM(l.Quantity * v.UnitsPerPack) AS Units
            FROM dbo.OrderLines AS l JOIN dbo.Variants AS v ON v.IDVariant = l.IDVariant
            WHERE l.IDOrder = {orderId} GROUP BY v.IDStockHolder
            """).ToListAsync(cancellationToken);
        await RestockAsync(orderId, held, $"Cancellation of order {orderNumber}", actor, now, cancellationToken);
    }

    /// <summary>Devuelve unidades a la existencia física y lo anota en el libro de inventario.</summary>
    public async Task RestockAsync(int orderId, IReadOnlyList<HeldUnits> held, string reason, int actor, DateTime now, CancellationToken cancellationToken)
    {
        // En orden ascendente, como la reserva y la confirmación del pago
        foreach (var units in held.OrderBy(item => item.HolderId))
        {
            var onHand = (await database.Database.SqlQuery<int>(
                    $"SELECT OnHandStock AS Value FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {units.HolderId}")
                .ToListAsync(cancellationToken))[0];
            var balance = onHand + units.Units;
            await database.Database.ExecuteSqlAsync($"UPDATE dbo.Variants SET OnHandStock = {balance} WHERE IDVariant = {units.HolderId}", cancellationToken);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser, IDOrder, CreatedAt)
                VALUES ({units.HolderId}, {ReturnMovement}, {units.Units}, {balance}, {reason}, {actor}, {orderId}, {now})
                """, cancellationToken);
        }
    }

    /// <summary>El dinero cobrado queda por devolver; entra al libro de dinero cuando el reembolso se marque como procesado.</summary>
    public Task OpenRefundAsync(int paymentId, string reason, DateTime now, CancellationToken cancellationToken)
    {
        var text = $"Order cancelled: {reason}";
        var trimmed = text.Length > 250 ? text[..250] : text;
        return database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.Refunds (IDPayment, IDReturn, Amount, Reason, Status, CreatedAt)
            SELECT IDPayment, NULL, Amount, {trimmed}, N'Pending', {now} FROM dbo.Payments WHERE IDPayment = {paymentId}
            """, cancellationToken);
    }
}
