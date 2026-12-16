using Microsoft.EntityFrameworkCore;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Dashboard.Features.GetSalesByPeriod;

/// <summary>
/// Lo mismo que <c>SP_Dashboard_SalesByPeriod</c>: una fila por día, semana (lunes) o mes de Guatemala, de la más antigua a la más
/// reciente, con ceros en los periodos sin ventas. Cada pedido cuenta en el periodo del día de Guatemala en que se pagó.
/// </summary>
internal sealed class GetSalesByPeriodHandler(DashboardDbContext database)
    : IQueryHandler<GetSalesByPeriodQuery, IReadOnlyList<SalesPointResponse>>
{
    public async Task<IReadOnlyList<SalesPointResponse>> HandleAsync(GetSalesByPeriodQuery query, CancellationToken cancellationToken)
    {
        var granularity = query.Granularity;
        var sold = await database.SoldOrders(query.Range)
            .Select(order => new
            {
                PaidAt = order.PaidAt!.Value,
                order.Total,
                Returned = database.Returns.Where(refund => refund.OrderId == order.Id).Sum(refund => (decimal?)refund.RefundAmount) ?? 0m,
            })
            .ToListAsync(cancellationToken);

        var byPeriod = sold
            .GroupBy(order => granularity.PeriodStart(ReportRange.LocalDay(order.PaidAt)))
            .ToDictionary(group => group.Key, group => group.ToList());

        var points = new List<SalesPointResponse>();
        var last = granularity.PeriodStart(query.Range.To);
        for (var period = granularity.PeriodStart(query.Range.From); period <= last; period = granularity.Next(period))
        {
            var orders = byPeriod.TryGetValue(period, out var inPeriod) ? inPeriod : [];
            var gross = orders.Sum(order => Cents.Of(order.Total));
            var returned = orders.Sum(order => Cents.Of(order.Returned));
            var net = gross - returned;
            points.Add(new SalesPointResponse(
                ApiDates.Day(period),
                orders.Count,
                Cents.Text(gross),
                Cents.Text(returned),
                Cents.Text(net),
                Cents.Text(Cents.Average(net, orders.Count))));
        }

        return points;
    }
}
