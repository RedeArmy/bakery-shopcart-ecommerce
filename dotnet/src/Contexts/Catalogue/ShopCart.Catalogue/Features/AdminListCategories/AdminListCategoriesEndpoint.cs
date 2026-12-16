using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Catalogue.Features.AdminListCategories;

internal static class AdminListCategoriesEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/categories", async (IQueryHandler<AdminListCategoriesQuery, IReadOnlyList<CategoryResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new AdminListCategoriesQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListCategories")
            .WithTags("Catalogue")
            .WithSummary("All categories, including inactive ones")
            .Produces<IReadOnlyList<CategoryResponse>>();
}
