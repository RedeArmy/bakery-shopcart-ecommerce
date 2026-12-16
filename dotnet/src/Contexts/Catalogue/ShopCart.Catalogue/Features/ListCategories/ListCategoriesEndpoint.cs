using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.ListCategories;

internal static class ListCategoriesEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/categories", async (IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryNodeResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListCategoriesQuery(), cancellationToken)))
            .WithName("listCategories")
            .WithTags("Catalogue")
            .WithSummary("Category tree")
            .Produces<IReadOnlyList<CategoryNodeResponse>>();
}
