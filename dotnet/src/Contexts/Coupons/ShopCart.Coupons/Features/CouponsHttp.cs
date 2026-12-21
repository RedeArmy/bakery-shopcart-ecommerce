using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using ShopCart.Coupons.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Coupons.Features;

/// <summary>Cuerpos de respuesta de las escrituras (openapi.yaml).</summary>
public sealed record CouponIdResponse(int IdCoupon);

public sealed record CouponStateResponse(int IdCoupon, bool IsActive);

public sealed record CouponDeletedResponse(int IdCoupon, bool Deleted);

/// <summary>Lo que comparten los endpoints: el cuerpo de un cupón y cómo se responde un fallo.</summary>
internal static partial class CouponsHttp
{
    /// <summary>Las condiciones del cupón, con las reglas de Zod de <c>couponFields</c>. El código no está: la edición lo ignora.</summary>
    public static CouponDetails ReadDetails(BodyReader body)
    {
        var type = body.RequiredChoice("type", CouponRules.Types);
        var value = body.RequiredMoney("value");
        var minimum = body.OptionalMoney("minimumAmount", "0.00");
        var startsAt = body.RequiredInstant("startsAt");
        var endsAt = body.RequiredInstant("endsAt");
        return new CouponDetails(
            type,
            decimal.Parse(value, CultureInfo.InvariantCulture),
            decimal.Parse(minimum, CultureInfo.InvariantCulture),
            startsAt,
            endsAt,
            body.OptionalPositive("totalUsageLimit"),
            body.OptionalPositive("perCustomerUsageLimit"),
            body.OptionalPositive("categoryId"));
    }

    /// <summary>El código se escribe en mayúsculas: «bienvenido10» y «BIENVENIDO10» son el mismo cupón.</summary>
    public static string ReadCode(BodyReader body)
    {
        var before = body.Issues.Count;
        var code = body.RequiredText("code", 30).ToUpperInvariant();
        if (body.Issues.Count == before && !CodeFormat().IsMatch(code))
        {
            body.Fail("code", "Invalid string: must match pattern ^[A-Z0-9_-]{3,30}$");
        }

        return code;
    }

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "INVALID_PARAMETER" => StatusCodes.Status400BadRequest,
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "CONFLICT" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message);
    }

    [GeneratedRegex("^[A-Z0-9_-]{3,30}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CodeFormat();
}
