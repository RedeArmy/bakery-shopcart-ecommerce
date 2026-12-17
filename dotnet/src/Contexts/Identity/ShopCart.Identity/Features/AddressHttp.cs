using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using ShopCart.Identity.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Features;

/// <summary>Cuerpo de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record AddressIdResponse(int IdAddress);

/// <summary>Lo que comparten los endpoints: el cuerpo y cómo se responde un fallo.</summary>
internal static partial class AddressHttp
{
    [GeneratedRegex(@"^[0-9+() -]{6,20}\z")]
    private static partial Regex PhoneFormat();

    public static AddressDetails ReadDetails(BodyReader body)
    {
        var label = body.RequiredText("label", 40);
        var recipient = body.RequiredText("recipient", 120);
        var phone = body.RequiredText("phone", 20);
        if (phone.Length > 0 && !PhoneFormat().IsMatch(phone))
        {
            body.Fail("phone", "phone must have 6 to 20 digits, spaces or + ( ) -");
        }

        return new AddressDetails(
            label,
            recipient,
            phone,
            body.RequiredText("line1", 200),
            body.OptionalText("line2", 200),
            body.RequiredText("municipality", 80),
            body.RequiredText("department", 80),
            body.OptionalText("reference", 200),
            body.OptionalFlag("isActive") ?? true);
    }

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status400BadRequest,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }
}
