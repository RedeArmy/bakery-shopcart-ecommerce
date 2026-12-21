using ShopCart.SharedKernel;

namespace ShopCart.Coupons.Domain;

/// <summary>Lo que el administrador escribe de un cupón (sin el código, que no se edita).</summary>
public sealed record CouponDetails(
    string Type,
    decimal Value,
    decimal MinimumAmount,
    DateTime StartsAt,
    DateTime EndsAt,
    int? TotalUsageLimit,
    int? PerCustomerUsageLimit,
    int? CategoryId);

/// <summary>Las reglas que antes vivían en <c>SP_Coupons_*</c>, con sus mismos códigos de error.</summary>
public static class CouponRules
{
    public const string Percentage = "Percentage";
    public const string FixedAmount = "FixedAmount";

    public static readonly IReadOnlyList<string> Types = [Percentage, FixedAmount];
    public static readonly IReadOnlyList<string> Filters = ["All", "Active", "Inactive", "Expired"];

    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can manage coupons.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Coupon not found.");
    public static readonly DomainError CategoryNotFound = new("NOT_FOUND", "Category not found.");
    public static readonly DomainError CodeInUse = new("CONFLICT", "A coupon with that code already exists.");
    public static readonly DomainError LimitBelowUses = new("BUSINESS_RULE_VIOLATION", "The total usage limit cannot be below the uses already consumed.");
    public static readonly DomainError StillActive = new("BUSINESS_RULE_VIOLATION", "Only a deactivated coupon can be deleted.");
    public static readonly DomainError AlreadyUsed = new("BUSINESS_RULE_VIOLATION", "A coupon that an order used cannot be deleted; it stays deactivated.");

    private static readonly DomainError Invalid = new(
        "INVALID_PARAMETER",
        "A Type (Percentage or FixedAmount), a Value above zero (up to 100 for a percentage), a MinimumAmount of zero or more, valid dates and positive limits are required.");

    /// <summary>
    /// Lo que la base de datos ya exigía y los esquemas del cuerpo no cubren: el valor es positivo, un porcentaje no pasa de 100 y la
    /// vigencia termina después de empezar. El formato del importe y los límites positivos ya los validó el lector del cuerpo.
    /// </summary>
    public static DomainError? Validate(CouponDetails details)
    {
        var valueIsValid = details.Value > 0 && (details.Type != Percentage || details.Value <= 100);
        return valueIsValid && details.MinimumAmount >= 0 && details.EndsAt > details.StartsAt ? null : Invalid;
    }

    /// <summary>
    /// El estado de un cupón sin depender de un cliente concreto: el límite por cliente no entra. Los extremos de la vigencia son
    /// inclusivos y un cupón desactivado lo es sea cual sea su fecha.
    /// </summary>
    public static string StatusOf(bool isActive, DateTime startsAt, DateTime endsAt, int? totalUsageLimit, int usageCount, DateTime now)
    {
        if (!isActive)
        {
            return "Inactive";
        }

        if (now < startsAt)
        {
            return "NotStarted";
        }

        if (now > endsAt)
        {
            return "Expired";
        }

        return totalUsageLimit is { } limit && usageCount >= limit ? "Exhausted" : "Active";
    }
}
