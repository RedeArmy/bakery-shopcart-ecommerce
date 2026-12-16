using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Catalogue.Features.GetProduct;

internal static class GetProductEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/products/{id}", (string id, HttpContext context, IQueryHandler<GetProductQuery, Result<ProductDetailResponse>> handler, CancellationToken cancellationToken) =>
                Handle(id, includeInactive: false, context, handler, cancellationToken))
            .WithName("getProduct")
            .WithTags("Catalogue")
            .WithSummary("Product with its variants and images")
            .Produces<ProductDetailResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);

    /// <summary>La misma ficha para la administración: ve también el producto y las variantes desactivados.</summary>
    public static void MapAdministration(RouteGroupBuilder group) =>
        group.MapGet("/products/{id}", (string id, HttpContext context, IQueryHandler<GetProductQuery, Result<ProductDetailResponse>> handler, CancellationToken cancellationToken) =>
                Handle(id, includeInactive: true, context, handler, cancellationToken))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminGetProduct")
            .WithTags("Catalogue")
            .WithSummary("Product, including inactive variants")
            .Produces<ProductDetailResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);

    private static async Task<IResult> Handle(
        string id,
        bool includeInactive,
        HttpContext context,
        IQueryHandler<GetProductQuery, Result<ProductDetailResponse>> handler,
        CancellationToken cancellationToken)
    {
        // El identificador se lee como texto: uno mal formado es un 400 con la forma del contrato, no un 404 de ruta
        if (!int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var productId) || productId < 1)
        {
            return ApiResults.ValidationFailed(context, [new ValidationIssue("id", "The product identifier must be a positive integer")]);
        }

        var result = await handler.HandleAsync(new GetProductQuery(productId, includeInactive), cancellationToken);
        return result.IsSuccess ? Results.Ok(result.Value) : ApiResults.NotFound(context, result.Error.Message);
    }
}
