using Microsoft.AspNetCore.Http;
using ShopCart.Catalogue.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Catalogue.Features;

/// <summary>Cuerpos de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record CategoryIdResponse(int IdCategory);

public sealed record CategoryStateResponse(int IdCategory, bool IsActive);

public sealed record ProductIdResponse(int IdProduct);

public sealed record ProductStateResponse(int IdProduct, bool IsActive);

/// <summary>Lo que comparten los endpoints de escritura: los cuerpos y cómo se responde un fallo.</summary>
internal static class CatalogueHttp
{
    public static CategoryDetails ReadCategory(BodyReader body) => new(
        body.RequiredText("name", 80),
        body.OptionalText("description", 300),
        body.OptionalId("parentId"));

    public static ProductDetails ReadProduct(BodyReader body) => new(
        body.RequiredId("categoryId"),
        body.RequiredText("name", 150),
        body.OptionalText("description", 1000),
        (byte)body.Whole("leadTimeDays", 0, byte.MaxValue, 0));

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "CONFLICT" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
