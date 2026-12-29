using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Reports;

internal sealed record GetTopProductsQuery(ReportRange Range, int Limit);
