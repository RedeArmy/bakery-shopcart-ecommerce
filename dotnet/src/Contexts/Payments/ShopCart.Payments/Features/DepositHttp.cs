using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features;

/// <summary>El estado HTTP de cada rechazo de las escrituras del depósito, el mismo que daban los procedimientos.</summary>
internal static class DepositHttp
{
    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "INVALID_PARAMETER" => StatusCodes.Status400BadRequest,
            "UNSUPPORTED_FILE_TYPE" => StatusCodes.Status415UnsupportedMediaType,
            "REFERENCE_ALREADY_USED" or "RESERVATION_EXPIRED" or "IDEMPOTENCY_KEY_IN_USE" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
