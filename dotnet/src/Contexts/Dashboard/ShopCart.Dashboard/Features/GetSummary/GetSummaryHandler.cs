using Microsoft.EntityFrameworkCore;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Dashboard.Features.GetSummary;

/// <summary>Lo mismo que <c>SP_Dashboard_Summary</c>: ventas del rango (pagadas y no canceladas, menos devoluciones) y tres contadores de hoy.</summary>
internal sealed class GetSummaryHandler(DashboardDbContext database)
    : IQueryHandler<GetSummaryQuery, SummaryResponse>
{
    private const byte PendingPayment = 1;
    private const byte UnderReview = 2;

    public async Task<SummaryResponse> HandleAsync(GetSummaryQuery query, CancellationToken cancellationToken)
    {
        var sold = database.SoldOrders(query.Range);
        var orders = await sold.CountAsync(cancellationToken);
        var gross = Cents.Of(await sold.SumAsync(order => order.Total, cancellationToken));
        var returned = Cents.Of(await (
            from refund in database.Returns
            join order in sold on refund.OrderId equals order.Id
            select refund.RefundAmount).SumAsync(cancellationToken));
        var net = gross - returned;

        var cutoff = await Abandonment.CutoffAsync(database, query.Now, cancellationToken);
        var abandoned = await database.Carts.CountAsync(
            cart => cart.Status == "Active" && cart.LastActivityAt <= cutoff && database.CartItems.Any(item => item.CartId == cart.Id),
            cancellationToken);
        var pending = await database.Orders.CountAsync(order => order.StatusId == PendingPayment, cancellationToken);
        var deposits = await database.Payments.CountAsync(
            payment => payment.PaymentStatusId == UnderReview
                && database.PaymentMethods.Any(method => method.Id == payment.PaymentMethodId && method.Kind == "Deposit"),
            cancellationToken);

        return new SummaryResponse(
            ApiDates.Day(query.Range.From),
            ApiDates.Day(query.Range.To),
            orders,
            Cents.Text(gross),
            Cents.Text(returned),
            Cents.Text(net),
            Cents.Text(Cents.Average(net, orders)),
            pending,
            deposits,
            abandoned);
    }
}
