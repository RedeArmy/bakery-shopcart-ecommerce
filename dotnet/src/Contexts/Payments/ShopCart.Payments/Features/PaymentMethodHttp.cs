using Microsoft.AspNetCore.Http;
using ShopCart.Payments.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Features;

/// <summary>Cuerpos de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record PaymentMethodIdResponse(int IdPaymentMethod);

public sealed record PaymentMethodStateResponse(int IdPaymentMethod, bool IsActive);

/// <summary>Lo que comparten los endpoints: el cuerpo, el identificador de la ruta y cómo se responde un fallo.</summary>
internal static class PaymentMethodHttp
{
    public static PaymentMethodDetails ReadDetails(BodyReader body) => new(
        body.RequiredText("title", 80),
        body.OptionalText("description", 300),
        body.RequiredFlag("appliesToDelivery"),
        body.RequiredFlag("appliesToPickup"));

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "PAYMENT_METHOD_TITLE_IN_USE" => StatusCodes.Status409Conflict,
            "INVALID_PARAMETER" => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }

    /// <summary>El identificador de la ruta. Uno que no cabe en la tabla simplemente no existe.</summary>
    public static (byte Id, IResult? Failure) Identifier(HttpContext context, string raw)
    {
        if (WriteRequests.ReadId(context, raw, out var id) is { } invalid)
        {
            return (0, invalid);
        }

        return id > byte.MaxValue ? ((byte)0, Failed(context, PaymentMethodRules.NotFound)) : ((byte)id, null);
    }
}
