using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Catalogue.Features.SearchProducts;

internal static class SearchProductsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/products", async (
                HttpContext context,
                IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var (query, issues) = SearchProductsRequest.Read(context.Request.Query);
                return query is null
                    ? ApiResults.ValidationFailed(context, issues)
                    : Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .WithName("searchProducts")
            .WithTags("Catalogue")
            .WithSummary("Search products")
            .Produces<PagedResult<ProductSummaryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
