using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.AdminListCategories;

/// <summary>
/// Todas las categorías, activas o no, como lista plana: la pantalla de mantenimiento arma lo que necesita y ve también las que
/// el público no ve. Mismo orden que el público, por nombre y luego por identificador.
/// </summary>
internal sealed class AdminListCategoriesHandler(CatalogueDbContext database)
    : IQueryHandler<AdminListCategoriesQuery, IReadOnlyList<CategoryResponse>>
{
    public async Task<IReadOnlyList<CategoryResponse>> HandleAsync(AdminListCategoriesQuery query, CancellationToken cancellationToken) =>
        await database.Categories
            .OrderBy(category => category.Name)
            .ThenBy(category => category.Id)
            .Select(category => new CategoryResponse(
                category.Id,
                category.ParentId,
                category.Name,
                category.Description,
                category.IsActive,
                database.Products.Count(product => product.CategoryId == category.Id && product.IsActive)))
            .ToListAsync(cancellationToken);
}
