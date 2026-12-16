namespace ShopCart.Catalogue.Features.SearchProducts;

/// <summary>Un producto del listado (<c>ProductSummary</c> en openapi.yaml). Los precios son el menor y el mayor de las variantes que pasaron el filtro.</summary>
public sealed record ProductSummaryResponse(
    int IdProduct,
    int IdCategory,
    string CategoryName,
    string Name,
    string? Description,
    int LeadTimeDays,
    bool IsActive,
    string? PrimaryImageUrl,
    string MinPrice,
    string MaxPrice,
    int Available);
