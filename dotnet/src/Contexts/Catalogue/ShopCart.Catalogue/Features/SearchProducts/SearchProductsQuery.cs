namespace ShopCart.Catalogue.Features.SearchProducts;

public enum ProductSort
{
    Name,
    PriceAscending,
    PriceDescending,
    Newest,
}

/// <summary>
/// Los filtros ya validados de la búsqueda. <c>Text</c> sin espacios sobrantes y nulo si quedó vacío. <c>IncludeInactive</c> lo fija la
/// administración: incluye productos y variantes desactivados; el público nunca lo recibe.
/// </summary>
public sealed record SearchProductsQuery(
    string? Text,
    int? CategoryId,
    decimal? MinPrice,
    decimal? MaxPrice,
    bool InStockOnly,
    ProductSort Sort,
    int Page,
    int Size,
    bool IncludeInactive = false);
