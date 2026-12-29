using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.GetTopProducts;

internal static class GetTopProductsEndpoint
{
    private const int DefaultLimit = 10;
    private const int MaxLimit = 50;

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/top-products", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<GetTopProductsQuery, IReadOnlyList<TopProductResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var (from, to) = DashboardRequest.Range(context.Request.Query, issues);
                var limit = QueryReader.Whole(context.Request.Query, "limit", DefaultLimit, 1, MaxLimit, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var range = ReportRange.Resolve(from, to, clock.UtcNow);
                return range.Violation() is { } message
                    ? ApiResults.InvalidParameter(context, message)
                    : Results.Ok(await handler.HandleAsync(new GetTopProductsQuery(range, limit), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardTopProducts")
            .WithTags("Dashboard")
            .WithSummary("Best sellers")
            .Produces<IReadOnlyList<TopProductResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
