using Microsoft.EntityFrameworkCore;

namespace ShopCart.PersistenceKernel;

/// <param name="OpenPaymentStatus">Estado en que quedan los pagos abiertos: 6 Expired (vencimiento) u 8 Cancelled (cancelación).</param>
/// <param name="Source">Quién lo origina en el historial del pago: Customer, Operator o Job.</param>
/// <param name="UserId">Nulo cuando lo hace el sistema.</param>
public sealed record PendingCancellation(int OrderId, byte OpenPaymentStatus, string Reason, string Source, int? UserId, DateTime Now);

/// <summary>
/// La cancelación de un pedido que no se ha pagado, que comparten quien cancela, el rechazo del último depósito y el vencimiento
/// (antes <c>SP_Orders_CancelPending</c>). Va en la transacción de quien llama, con los bloqueos de siempre: pedido, pagos y variantes
/// en orden ascendente.
/// </summary>
public static class PendingOrderCancellation
{
    private const byte Pending = 1;
    private const byte Cancelled = 6;

    private static readonly AuditSubject Orders = new("Orders", "Order");

    /// <summary>Cancela el pedido. Repetirlo no hace nada; la bitácora se guarda con <c>SaveChanges</c> de quien llama.</summary>
    public static async Task CancelPendingOrderAsync(this DbContext database, PendingCancellation request, CancellationToken cancellationToken)
    {
        var (orderId, openStatus, reason, source, userId, now) = request;
        var order = (await database.Database.SqlQuery<HeldOrder>($"""
            SELECT IDOrderStatus AS StatusId, IDCoupon AS CouponId FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {orderId}
            """).ToListAsync(cancellationToken)).SingleOrDefault()
            ?? throw new InvalidOperationException("Order not found.");
        if (order.StatusId == Cancelled)
        {
            return;
        }

        if (order.StatusId != Pending)
        {
            throw new InvalidOperationException("Only an order pending payment can be cancelled here.");
        }

        var comment = reason.Trim();
        comment = comment.Length > 250 ? comment[..250] : comment;
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Orders SET IDOrderStatus = {Cancelled} WHERE IDOrder = {orderId}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt, Comment)
            VALUES ({orderId}, {Pending}, {Cancelled}, {userId}, {now}, {comment})
            """, cancellationToken);

        // IX_Payments_Order busca solo los pagos de este pedido: por el índice de estado se esperaba con las filas de otros pedidos
        var open = await database.Database.SqlQuery<OpenPayment>($"""
            SELECT IDPayment AS Id, IDPaymentStatus AS StatusId FROM dbo.Payments WITH (UPDLOCK, ROWLOCK, INDEX(IX_Payments_Order))
            WHERE IDOrder = {orderId} AND IDPaymentStatus IN (1, 2)
            """).ToListAsync(cancellationToken);
        foreach (var payment in open)
        {
            await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.Payments SET IDPaymentStatus = {openStatus}, ResolvedAt = {now} WHERE IDPayment = {payment.Id}", cancellationToken);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
                VALUES ({payment.Id}, {payment.StatusId}, {openStatus}, {userId}, {source}, {now}, {comment})
                """, cancellationToken);
        }

        await ReleaseStockAsync(database, orderId, cancellationToken);

        // El cupón vuelve a estar disponible: se anula el uso y se devuelve al contador
        if (order.CouponId is { } coupon
            && await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.CouponUsages SET IsVoided = 1 WHERE IDOrder = {orderId} AND IsVoided = 0", cancellationToken) > 0)
        {
            await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.Coupons SET UsageCount = UsageCount - 1 WHERE IDCoupon = {coupon} AND UsageCount > 0", cancellationToken);
        }

        database.Record(userId, Orders, orderId, "StatusChange", new { IDOrderStatus = Pending }, new { IDOrderStatus = Cancelled });
        await database.EnqueueAsync(OutboxKinds.OrderCancelled, orderId, cancellationToken);
    }

    private static async Task ReleaseStockAsync(DbContext database, int orderId, CancellationToken cancellationToken)
    {
        var reservation = (await database.Database.SqlQuery<int>(
                $"SELECT TOP (1) IDReservation AS Value FROM dbo.Reservations WHERE IDOrder = {orderId} AND Status = N'Active'")
            .ToListAsync(cancellationToken)).Cast<int?>().FirstOrDefault();
        if (reservation is null)
        {
            return;
        }

        var held = await database.Database.SqlQuery<ReleasedUnits>($"""
            SELECT v.IDStockHolder AS HolderId, SUM(l.Quantity * v.UnitsPerPack) AS Units
            FROM dbo.ReservationLines AS l JOIN dbo.Variants AS v ON v.IDVariant = l.IDVariant
            WHERE l.IDReservation = {reservation} GROUP BY v.IDStockHolder
            """).ToListAsync(cancellationToken);
        var ordered = held.OrderBy(item => item.HolderId).ToList();
        foreach (var units in ordered)
        {
            await database.Database.SqlQuery<int>($"SELECT IDVariant AS Value FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {units.HolderId}")
                .ToListAsync(cancellationToken);
        }

        foreach (var units in ordered)
        {
            await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.Variants SET ReservedStock = ReservedStock - {units.Units} WHERE IDVariant = {units.HolderId}", cancellationToken);
        }

        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Reservations SET Status = N'Released' WHERE IDReservation = {reservation}", cancellationToken);
    }

    private sealed record HeldOrder(byte StatusId, int? CouponId);

    private sealed record OpenPayment(int Id, byte StatusId);

    private sealed record ReleasedUnits(int HolderId, int Units);
}
