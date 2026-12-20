using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Inventory.Features;

/// <summary>El movimiento creado (<c>Movement</c> en openapi.yaml). Viaja como texto porque la columna es BIGINT; nulo si no hubo.</summary>
public sealed record MovementResponse(string? IdMovement);

internal static class InventoryHttp
{
    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "INVALID_PARAMETER" => StatusCodes.Status400BadRequest,
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
