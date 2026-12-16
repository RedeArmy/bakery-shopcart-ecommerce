using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.ListAbandonedCarts;

internal static class ListAbandonedCartsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/abandoned-carts", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<ListAbandonedCartsQuery, PagedResult<AbandonedCartResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var (page, size) = QueryReader.Paging(context.Request.Query, issues);
                return issues.Count > 0
                    ? ApiResults.ValidationFailed(context, issues)
                    : Results.Ok(await handler.HandleAsync(new ListAbandonedCartsQuery(page, size, clock.UtcNow), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardAbandonedCarts")
            .WithTags("Dashboard")
            .WithSummary("Abandoned carts, most valuable first")
            .Produces<PagedResult<AbandonedCartResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
