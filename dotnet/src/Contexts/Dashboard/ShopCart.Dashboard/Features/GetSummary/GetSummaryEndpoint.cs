using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.GetSummary;

internal static class GetSummaryEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/summary", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<GetSummaryQuery, SummaryResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var (from, to) = DashboardRequest.Range(context.Request.Query, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var now = clock.UtcNow;
                var range = ReportRange.Resolve(from, to, now);
                return range.Violation() is { } message
                    ? ApiResults.InvalidParameter(context, message)
                    : Results.Ok(await handler.HandleAsync(new GetSummaryQuery(range, now), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardSummary")
            .WithTags("Dashboard")
            .WithSummary("Headline figures for a range")
            .Produces<SummaryResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
