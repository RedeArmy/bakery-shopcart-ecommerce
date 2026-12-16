namespace ShopCart.Catalogue.Features.AdminListCategories;

/// <summary>Una categoría de la lista plana de la administración (<c>Category</c> en openapi.yaml): sin hijos, el padre va por identificador.</summary>
public sealed record CategoryResponse(
    int IdCategory,
    int? IdParentCategory,
    string Name,
    string? Description,
    bool IsActive,
    int ActiveProducts);
