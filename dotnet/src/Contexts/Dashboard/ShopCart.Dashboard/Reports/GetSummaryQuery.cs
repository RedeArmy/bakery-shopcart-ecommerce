using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Reports;

internal sealed record GetSummaryQuery(ReportRange Range, DateTimeOffset Now);
