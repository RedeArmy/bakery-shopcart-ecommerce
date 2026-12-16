using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Catalogue.Features.SearchProducts;

internal static class SearchProductsEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/products", (HttpContext context, IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>> handler, CancellationToken cancellationToken) =>
                Handle(context, includeInactive: false, handler, cancellationToken))
            .WithName("searchProducts")
            .WithTags("Catalogue")
            .WithSummary("Search products")
            .Produces<PagedResult<ProductSummaryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);

    /// <summary>La misma búsqueda para la administración: incluye productos y variantes desactivados.</summary>
    public static void MapAdministration(RouteGroupBuilder group) =>
        group.MapGet("/products", (HttpContext context, IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>> handler, CancellationToken cancellationToken) =>
                Handle(context, includeInactive: true, handler, cancellationToken))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminSearchProducts")
            .WithTags("Catalogue")
            .WithSummary("Search products, including inactive ones")
            .Produces<PagedResult<ProductSummaryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);

    private static async Task<IResult> Handle(
        HttpContext context,
        bool includeInactive,
        IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>> handler,
        CancellationToken cancellationToken)
    {
        var (query, issues) = SearchProductsRequest.Read(context.Request.Query);
        return query is null
            ? ApiResults.ValidationFailed(context, issues)
            : Results.Ok(await handler.HandleAsync(query with { IncludeInactive = includeInactive }, cancellationToken));
    }
}
