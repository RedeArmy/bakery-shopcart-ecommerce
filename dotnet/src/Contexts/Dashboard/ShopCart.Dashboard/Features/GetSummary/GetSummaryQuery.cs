using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Features.GetSummary;

internal sealed record GetSummaryQuery(ReportRange Range, DateTimeOffset Now);
