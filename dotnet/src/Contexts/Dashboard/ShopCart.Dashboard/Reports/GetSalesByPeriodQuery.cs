using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Reports;

internal sealed record GetSalesByPeriodQuery(ReportRange Range, Granularity Granularity);
