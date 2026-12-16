using Microsoft.EntityFrameworkCore;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Dashboard.Features.ListAbandonedCarts;

/// <summary>
/// Lo mismo que <c>SP_Dashboard_AbandonedCarts</c>: carritos activos con productos y sin actividad desde el umbral, el de más valor primero.
/// El valor estimado usa los precios vigentes, sin cupón. Las horas inactivo son las que cuenta <c>DATEDIFF(HOUR)</c>: los cambios de hora
/// del reloj entre la última actividad y ahora, no las horas transcurridas.
/// </summary>
internal sealed class ListAbandonedCartsHandler(DashboardDbContext database)
    : IQueryHandler<ListAbandonedCartsQuery, PagedResult<AbandonedCartResponse>>
{
    public async Task<PagedResult<AbandonedCartResponse>> HandleAsync(ListAbandonedCartsQuery query, CancellationToken cancellationToken)
    {
        var cutoff = await Abandonment.CutoffAsync(database, query.Now, cancellationToken);
        var carts =
            from cart in database.Carts
            where cart.Status == "Active" && cart.LastActivityAt <= cutoff
            join item in database.CartItems on cart.Id equals item.CartId
            join variant in database.Variants on item.VariantId equals variant.Id
            group new { item.Quantity, variant.Price } by new { cart.Id, cart.UserId, cart.LastActivityAt } into lines
            select new
            {
                lines.Key.Id,
                lines.Key.UserId,
                lines.Key.LastActivityAt,
                ItemCount = lines.Sum(line => line.Quantity),
                Estimated = lines.Sum(line => line.Price * line.Quantity),
            };

        var total = await carts.CountAsync(cancellationToken);
        var page = await carts
            .OrderByDescending(cart => cart.Estimated)
            .ThenByDescending(cart => cart.Id)
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);

        var userIds = page.Where(cart => cart.UserId != null).Select(cart => cart.UserId!.Value).Distinct().ToList();
        var customers = await database.Customers
            .Where(customer => userIds.Contains(customer.Id))
            .ToDictionaryAsync(customer => customer.Id, cancellationToken);

        var now = query.Now.UtcDateTime;
        var items = page
            .Select(cart =>
            {
                var customer = cart.UserId is { } id ? customers.GetValueOrDefault(id) : null;
                return new AbandonedCartResponse(
                    cart.Id,
                    cart.UserId,
                    customer?.FullName,
                    customer?.Email,
                    cart.ItemCount,
                    Cents.Text(Cents.Of(cart.Estimated)),
                    ApiDates.Instant(cart.LastActivityAt),
                    HourBoundaries(cart.LastActivityAt, now));
            })
            .ToList();
        return new PagedResult<AbandonedCartResponse>(items, query.Page, query.Size, total);
    }

    private static int HourBoundaries(DateTime from, DateTime to) =>
        (int)((to.Ticks / TimeSpan.TicksPerHour) - (from.Ticks / TimeSpan.TicksPerHour));
}
