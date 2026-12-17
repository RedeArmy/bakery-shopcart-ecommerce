using Microsoft.AspNetCore.Http;
using ShopCart.Catalogue.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Catalogue.Features;

/// <summary>Cuerpos de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record CategoryIdResponse(int IdCategory);

public sealed record CategoryStateResponse(int IdCategory, bool IsActive);

/// <summary>Lo que comparten los endpoints de escritura: el cuerpo y cómo se responde un fallo.</summary>
internal static class CategoryHttp
{
    public static CategoryDetails ReadDetails(BodyReader body) => new(
        body.RequiredText("name", 80),
        body.OptionalText("description", 300),
        body.OptionalId("parentId"));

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
