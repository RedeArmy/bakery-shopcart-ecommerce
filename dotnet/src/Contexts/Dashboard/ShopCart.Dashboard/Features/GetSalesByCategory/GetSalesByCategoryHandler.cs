using Microsoft.EntityFrameworkCore;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Dashboard.Features.GetSalesByCategory;

/// <summary>
/// Lo mismo que <c>SP_Dashboard_SalesByCategory</c>: la categoría es la congelada en la línea, así que un producto movido de categoría no
/// reescribe el pasado. Primero la que más vendió; una categoría que ya no existe no aparece.
/// </summary>
internal sealed class GetSalesByCategoryHandler(DashboardDbContext database)
    : IQueryHandler<GetSalesByCategoryQuery, IReadOnlyList<CategorySalesResponse>>
{
    public async Task<IReadOnlyList<CategorySalesResponse>> HandleAsync(GetSalesByCategoryQuery query, CancellationToken cancellationToken)
    {
        var lines = database.SoldLines(query.Range);
        var sales = await lines
            .GroupBy(line => line.CategoryId)
            .Select(group => new
            {
                CategoryId = group.Key,
                Orders = group.Select(line => line.OrderId).Distinct().Count(),
                Units = group.Sum(line => line.Units),
                Gross = group.Sum(line => line.LineTotal),
            })
            .ToListAsync(cancellationToken);
        var refunds = await database.SoldRefunds(lines)
            .GroupBy(refund => refund.CategoryId)
            .Select(group => new { CategoryId = group.Key, Amount = group.Sum(refund => refund.Amount) })
            .ToDictionaryAsync(refund => refund.CategoryId, refund => refund.Amount, cancellationToken);
        var names = await database.Categories
            .Where(category => sales.Select(sale => sale.CategoryId).Contains(category.Id))
            .ToDictionaryAsync(category => category.Id, category => category.Name, cancellationToken);

        return sales
            .Where(sale => names.ContainsKey(sale.CategoryId))
            .Select(sale => (Sale: sale, NetCents: Cents.Of(sale.Gross) - Cents.Of(refunds.GetValueOrDefault(sale.CategoryId))))
            .OrderByDescending(entry => entry.NetCents)
            .ThenBy(entry => entry.Sale.CategoryId)
            .Select(entry => new CategorySalesResponse(
                entry.Sale.CategoryId,
                names[entry.Sale.CategoryId],
                entry.Sale.Orders,
                entry.Sale.Units,
                Cents.Text(entry.NetCents)))
            .ToList();
    }
}
