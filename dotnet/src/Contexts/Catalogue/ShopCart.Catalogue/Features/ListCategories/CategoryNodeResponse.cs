namespace ShopCart.Catalogue.Features.ListCategories;

/// <summary>Una categoría con sus subcategorías (<c>CategoryNode</c> en openapi.yaml).</summary>
public sealed class CategoryNodeResponse
{
    public required int IdCategory { get; init; }

    public required int? IdParentCategory { get; init; }

    public required string Name { get; init; }

    public required string? Description { get; init; }

    public required bool IsActive { get; init; }

    public required int ActiveProducts { get; init; }

    public List<CategoryNodeResponse> Children { get; } = [];
}
