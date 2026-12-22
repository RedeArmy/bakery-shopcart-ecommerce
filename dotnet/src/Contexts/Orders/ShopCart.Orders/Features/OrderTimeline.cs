using Microsoft.EntityFrameworkCore;
using ShopCart.Orders.Infrastructure;
using ShopCart.WebKernel;

namespace ShopCart.Orders.Features;

/// <summary>Lo que el detalle y el rastreo comparten: el estado del último pago y la historia del pedido con los avisos del depósito.</summary>
internal static class OrderTimeline
{
    // Estados de pago que se cuentan en la historia del pedido: 2 en revisión y 4 rechazado
    private const byte UnderReview = 2;
    private const byte Rejected = 4;

    public static Task<string?> PaymentStatusAsync(this OrdersDbContext database, int order, CancellationToken cancellationToken) =>
        (from payment in database.Payments
         join status in database.PaymentStatuses on payment.StatusId equals status.Id
         where payment.OrderId == order
         orderby payment.Id descending
         select status.Name).FirstOrDefaultAsync(cancellationToken);

    /// <param name="withDetail">El detalle muestra además el estado anterior y el comentario; el rastreo público, no.</param>
    public static async Task<IReadOnlyList<OrderHistoryResponse>> HistoryAsync(
        this OrdersDbContext database, int order, bool withDetail, CancellationToken cancellationToken)
    {
        var changes = await (
            from change in database.History
            join status in database.Statuses on change.NewStatusId equals status.Id
            where change.OrderId == order
            orderby change.Id
            select new { change.PreviousStatusId, change.NewStatusId, status.Name, change.CreatedAt, change.Comment })
            .ToListAsync(cancellationToken);
        var deposits = await (
            from change in database.PaymentHistory
            join payment in database.Payments on change.PaymentId equals payment.Id
            where payment.OrderId == order && (change.NewStatusId == UnderReview || change.NewStatusId == Rejected)
            orderby change.Id
            select new { change.NewStatusId, change.CreatedAt })
            .ToListAsync(cancellationToken);

        return changes
            .Select(change => (At: change.CreatedAt, Entry: new OrderHistoryResponse(
                withDetail ? change.PreviousStatusId : null,
                change.NewStatusId,
                change.Name,
                ApiDates.Instant(change.CreatedAt),
                withDetail ? change.Comment : null)))
            .Concat(deposits.Select(change => (At: change.CreatedAt, Entry: new OrderHistoryResponse(
                null,
                null,
                change.NewStatusId == UnderReview ? "PaymentUnderReview" : "PaymentRejected",
                ApiDates.Instant(change.CreatedAt),
                null))))
            .OrderBy(item => item.At)
            .Select(item => item.Entry)
            .ToList();
    }
}
