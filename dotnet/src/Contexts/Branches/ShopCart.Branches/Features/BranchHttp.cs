using Microsoft.AspNetCore.Http;
using ShopCart.Branches.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Branches.Features;

/// <summary>Cuerpos de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record BranchIdResponse(int IdBranch);

public sealed record BranchStateResponse(int IdBranch, bool IsActive);

/// <summary>Lo que comparten los endpoints: el cuerpo y cómo se responde un fallo.</summary>
internal static class BranchHttp
{
    public static BranchDetails ReadDetails(BodyReader body) => new(
        body.RequiredText("name", 80),
        body.RequiredText("line1", 200),
        body.RequiredText("municipality", 80),
        body.RequiredText("department", 80),
        body.OptionalText("phone", 20),
        body.OptionalText("openingHours", 200));

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "BRANCH_NAME_IN_USE" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
