using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Coupons.Domain;
using ShopCart.Coupons.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Coupons.Features.ListCoupons;

/// <summary>Sin <c>Status</c> manda <c>IncludeInactive</c>; con él manda el estado.</summary>
public sealed record ListCouponsQuery(bool IncludeInactive, string? Status, int Page, int Size);

/// <summary>Un cupón de la lista (<c>Coupon</c> en openapi.yaml). Los importes viajan como texto con dos decimales.</summary>
public sealed record CouponResponse(
    int IdCoupon,
    string Code,
    string Type,
    string Value,
    string MinimumAmount,
    string StartsAt,
    string EndsAt,
    int? TotalUsageLimit,
    int? PerCustomerUsageLimit,
    int UsageCount,
    int? IdCategory,
    bool IsActive,
    string Status);

internal sealed class ListCouponsHandler(CouponsDbContext database, IClock clock)
    : IQueryHandler<ListCouponsQuery, PagedResult<CouponResponse>>
{
    public async Task<PagedResult<CouponResponse>> HandleAsync(ListCouponsQuery query, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var filtered = Filter(database.Coupons, query, now);
        var total = await filtered.CountAsync(cancellationToken);
        var rows = await filtered
            .OrderByDescending(coupon => coupon.Id)
            .Skip((int)Math.Min((query.Page - 1L) * query.Size, int.MaxValue))
            .Take(query.Size)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new CouponResponse(
                row.Id,
                row.Code,
                row.Type,
                CouponWriter.Text(row.Value),
                CouponWriter.Text(row.MinimumAmount),
                ApiDates.Instant(row.StartsAt),
                ApiDates.Instant(row.EndsAt),
                row.TotalUsageLimit,
                row.PerCustomerUsageLimit,
                row.UsageCount,
                row.CategoryId,
                row.IsActive,
                CouponRules.StatusOf(row.IsActive, row.StartsAt, row.EndsAt, row.TotalUsageLimit, row.UsageCount, now)))
            .ToList();
        return new PagedResult<CouponResponse>(items, query.Page, query.Size, total);
    }

    // «Active» es lo que hoy se puede aplicar: la misma condición que el estado del mismo nombre
    private static IQueryable<CouponRow> Filter(IQueryable<CouponRow> coupons, ListCouponsQuery query, DateTime now) => query.Status switch
    {
        null => query.IncludeInactive ? coupons : coupons.Where(coupon => coupon.IsActive),
        "All" => coupons,
        "Inactive" => coupons.Where(coupon => !coupon.IsActive),
        "Expired" => coupons.Where(coupon => coupon.IsActive && now > coupon.EndsAt),
        _ => coupons.Where(coupon => coupon.IsActive && now >= coupon.StartsAt && now <= coupon.EndsAt
            && (coupon.TotalUsageLimit == null || coupon.UsageCount < coupon.TotalUsageLimit)),
    };
}

internal static class ListCouponsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/coupons", async (
                HttpContext context,
                IQueryHandler<ListCouponsQuery, PagedResult<CouponResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var request = context.Request.Query;
                var issues = new List<ValidationIssue>();
                var (page, size) = QueryReader.Paging(request, issues);
                var includeInactive = QueryReader.Flag(request, "includeInactive", issues) ?? false;
                var status = request.ContainsKey("status") ? QueryReader.Choice(request, "status", CouponRules.Filters, string.Empty, issues) : null;
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                return Results.Ok(await handler.HandleAsync(new ListCouponsQuery(includeInactive, status, page, size), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListCoupons")
            .WithTags("Coupons")
            .WithSummary("Coupons with their status")
            .Produces<PagedResult<CouponResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
