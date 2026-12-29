using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.GetSalesByCategory;

internal static class GetSalesByCategoryEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/sales-by-category", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<GetSalesByCategoryQuery, IReadOnlyList<CategorySalesResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var (from, to) = DashboardRequest.Range(context.Request.Query, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var range = ReportRange.Resolve(from, to, clock.UtcNow);
                return range.Violation() is { } message
                    ? ApiResults.InvalidParameter(context, message)
                    : Results.Ok(await handler.HandleAsync(new GetSalesByCategoryQuery(range), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardSalesByCategory")
            .WithTags("Dashboard")
            .WithSummary("Sales per category, net of returns, biggest first")
            .Produces<IReadOnlyList<CategorySalesResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
