namespace ShopCart.Catalogue.Features.SearchProducts;

public enum ProductSort
{
    Name,
    PriceAscending,
    PriceDescending,
    Newest,
}

/// <summary>Los filtros ya validados de la búsqueda pública. <c>Text</c> sin espacios sobrantes y nulo si quedó vacío.</summary>
public sealed record SearchProductsQuery(
    string? Text,
    int? CategoryId,
    decimal? MinPrice,
    decimal? MaxPrice,
    bool InStockOnly,
    ProductSort Sort,
    int Page,
    int Size);
