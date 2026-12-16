using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Features.GetTopProducts;

internal sealed record GetTopProductsQuery(ReportRange Range, int Limit);
