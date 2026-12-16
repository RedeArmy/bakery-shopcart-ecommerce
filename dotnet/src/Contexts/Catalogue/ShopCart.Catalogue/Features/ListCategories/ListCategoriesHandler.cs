using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.ListCategories;

/// <summary>
/// El árbol de categorías activas. La base entrega una lista plana y aquí se arma el árbol: una categoría cuyo padre no está entre
/// las activas (desactivado o ausente) queda como raíz, para que no desaparezca del catálogo con él.
/// </summary>
internal sealed class ListCategoriesHandler(CatalogueDbContext database)
    : IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryNodeResponse>>
{
    public async Task<IReadOnlyList<CategoryNodeResponse>> HandleAsync(ListCategoriesQuery query, CancellationToken cancellationToken)
    {
        var flat = await database.Categories
            .Where(category => category.IsActive)
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .Select(category => new CategoryNodeResponse
            {
                IdCategory = category.Id,
                IdParentCategory = category.ParentId,
                Name = category.Name,
                Description = category.Description,
                IsActive = category.IsActive,
                ActiveProducts = database.Products.Count(product => product.CategoryId == category.Id && product.IsActive),
            })
            .ToListAsync(cancellationToken);

        var byId = flat.ToDictionary(node => node.IdCategory);
        var roots = new List<CategoryNodeResponse>();
        foreach (var node in flat)
        {
            if (node.IdParentCategory is { } parentId && byId.TryGetValue(parentId, out var parent))
            {
                parent.Children.Add(node);
            }
            else
            {
                roots.Add(node);
            }
        }

        return roots;
    }
}
