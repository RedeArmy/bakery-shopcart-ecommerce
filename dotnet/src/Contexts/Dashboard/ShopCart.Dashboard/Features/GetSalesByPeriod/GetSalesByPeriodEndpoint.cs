using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.GetSalesByPeriod;

internal static class GetSalesByPeriodEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/sales", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<GetSalesByPeriodQuery, IReadOnlyList<SalesPointResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var (from, to) = DashboardRequest.Range(context.Request.Query, issues);
                var granularity = GranularityExtensions.Parse(
                    QueryReader.Choice(context.Request.Query, "granularity", GranularityExtensions.Names, "day", issues));
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var range = ReportRange.Resolve(from, to, clock.UtcNow);
                return range.Violation(granularity) is { } message
                    ? ApiResults.InvalidParameter(context, message)
                    : Results.Ok(await handler.HandleAsync(new GetSalesByPeriodQuery(range, granularity), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardSales")
            .WithTags("Dashboard")
            .WithSummary("Sales per day, week or month")
            .Produces<IReadOnlyList<SalesPointResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
