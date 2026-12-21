namespace ShopCart.Pricing.Domain;

/// <summary>Cómo descuenta un cupón: un porcentaje del importe elegible o un monto fijo con tope en ese importe.</summary>
public enum CouponType
{
    Percentage,
    FixedAmount,
}

/// <summary>Por qué un cupón vale o no vale para un carrito. Los nombres son los de <c>FU_Coupons_Status</c>.</summary>
public enum CouponReason
{
    Valid,
    NotFound,
    Inactive,
    NotStarted,
    Expired,
    Exhausted,
    PerCustomerLimit,
    NoEligibleItems,
    BelowMinimum,
}

/// <summary>
/// Las condiciones de un cupón, tal como las guarda la base. <paramref name="ValueUnits"/> es el valor por cien: 12,50 % son 1250 y
/// 5,00 quetzales son 500, para no calcular nunca con decimales.
/// </summary>
public sealed record CouponTerms(
    CouponType Type,
    long ValueUnits,
    long MinimumCents,
    bool IsActive,
    DateTime StartsAt,
    DateTime EndsAt,
    int? TotalUsageLimit,
    int UsageCount,
    int? PerCustomerUsageLimit);

/// <summary>Cómo se rechaza un cupón: el código estable que ve el cliente, su estado HTTP y el texto.</summary>
public sealed record CouponRejection(string Code, int Status, string Message);

public static class CouponRules
{
    /// <summary>
    /// La razón por la que un cupón vale o no, evaluada en el mismo orden que <c>FU_Coupons_Status</c>. Quién cuenta los usos de la
    /// persona (todas las cuentas con el mismo correo normalizado) es dato, no regla: llega en <paramref name="customerUses"/>.
    /// </summary>
    public static CouponReason StatusOf(CouponTerms? coupon, int customerUses, long eligibleCents, DateTime now)
    {
        if (coupon is null)
        {
            return CouponReason.NotFound;
        }

        if (!coupon.IsActive)
        {
            return CouponReason.Inactive;
        }

        if (now < coupon.StartsAt)
        {
            return CouponReason.NotStarted;
        }

        if (now > coupon.EndsAt)
        {
            return CouponReason.Expired;
        }

        if (coupon.TotalUsageLimit is { } total && coupon.UsageCount >= total)
        {
            return CouponReason.Exhausted;
        }

        if (coupon.PerCustomerUsageLimit is { } perCustomer && customerUses >= perCustomer)
        {
            return CouponReason.PerCustomerLimit;
        }

        if (eligibleCents <= 0)
        {
            return CouponReason.NoEligibleItems;
        }

        return eligibleCents < coupon.MinimumCents ? CouponReason.BelowMinimum : CouponReason.Valid;
    }

    /// <summary>Lo que se le responde a quien intenta aplicar un cupón que no vale; <c>null</c> si vale.</summary>
    public static CouponRejection? RejectionOf(CouponReason reason) => reason switch
    {
        CouponReason.Valid => null,
        CouponReason.NotFound => new("COUPON_NOT_FOUND", 404, "The coupon does not exist."),
        CouponReason.Inactive => new("COUPON_INACTIVE", 422, "The coupon is not active."),
        CouponReason.NotStarted => new("COUPON_NOT_STARTED", 422, "The coupon is not valid yet."),
        CouponReason.Expired => new("COUPON_EXPIRED", 422, "The coupon has expired."),
        CouponReason.Exhausted => new("COUPON_EXHAUSTED", 409, "The coupon has reached its usage limit."),
        CouponReason.PerCustomerLimit => new("COUPON_ALREADY_USED", 422, "You have already used this coupon."),
        CouponReason.NoEligibleItems => new("COUPON_NOT_APPLICABLE", 422, "No item of the cart is covered by this coupon."),
        CouponReason.BelowMinimum => new("COUPON_MINIMUM_NOT_MET", 422, "The cart is below the minimum amount of this coupon."),
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
