using Microsoft.EntityFrameworkCore;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Dashboard.Features.GetTopProducts;

/// <summary>
/// Lo mismo que <c>SP_Dashboard_TopProducts</c>: por producto, ordenado por unidades vendidas menos devueltas, luego por importe neto y
/// luego por identificador. Un producto con todas sus unidades devueltas no aparece.
/// </summary>
internal sealed class GetTopProductsHandler(DashboardDbContext database)
    : IQueryHandler<GetTopProductsQuery, IReadOnlyList<TopProductResponse>>
{
    public async Task<IReadOnlyList<TopProductResponse>> HandleAsync(GetTopProductsQuery query, CancellationToken cancellationToken)
    {
        var lines = database.SoldLines(query.Range);
        var sales = await lines
            .GroupBy(line => line.ProductId)
            .Select(group => new
            {
                ProductId = group.Key,
                Units = group.Sum(line => line.Units),
                Gross = group.Sum(line => line.LineTotal),
            })
            .Where(sale => sale.Units > 0)
            .ToListAsync(cancellationToken);
        var refunds = await database.SoldRefunds(lines)
            .GroupBy(refund => refund.ProductId)
            .Select(group => new { ProductId = group.Key, Amount = group.Sum(refund => refund.Amount) })
            .ToDictionaryAsync(refund => refund.ProductId, refund => refund.Amount, cancellationToken);
        var names = await database.Products
            .Where(product => sales.Select(sale => sale.ProductId).Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, product => product.Name, cancellationToken);

        return sales
            .Where(sale => names.ContainsKey(sale.ProductId))
            .Select(sale => (Sale: sale, NetCents: Cents.Of(sale.Gross) - Cents.Of(refunds.GetValueOrDefault(sale.ProductId))))
            .OrderByDescending(entry => entry.Sale.Units)
            .ThenByDescending(entry => entry.NetCents)
            .ThenBy(entry => entry.Sale.ProductId)
            .Take(query.Limit)
            .Select((entry, index) => new TopProductResponse(
                index + 1,
                entry.Sale.ProductId,
                names[entry.Sale.ProductId],
                entry.Sale.Units,
                Cents.Text(entry.NetCents)))
            .ToList();
    }
}
