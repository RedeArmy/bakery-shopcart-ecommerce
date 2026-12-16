using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Features.GetSalesByPeriod;

internal sealed record GetSalesByPeriodQuery(ReportRange Range, Granularity Granularity);
