using ShopCart.SharedKernel;

namespace ShopCart.Pricing.Domain;

/// <summary>
/// Una línea del carrito con el precio vigente de su variante. <paramref name="IsEligible"/> dice si el cupón la cubre (su categoría
/// es la del cupón o una de sus descendientes): recorrer las categorías es dato, no regla.
/// </summary>
public sealed record PricedLine(int Id, long UnitCents, int Quantity, bool IsEligible)
{
    public long LineCents => checked(UnitCents * Quantity);
}

/// <summary>El descuento de una línea, ya repartido.</summary>
public sealed record LineDiscount(int Id, long DiscountCents);

/// <summary>Lo que se descuenta en total, sobre qué importe y cuánto toca a cada línea.</summary>
public sealed record DiscountAllocation(long TotalCents, long EligibleCents, IReadOnlyList<LineDiscount> Lines);

/// <summary>Los importes de un carrito, en centavos. <c>CouponReason</c> es <c>null</c> si el carrito no lleva cupón.</summary>
public sealed record CartTotals(
    long SubtotalCents,
    long DiscountCents,
    long TotalCents,
    long VatCents,
    long BaseCents,
    CouponReason? CouponReason);

public static class CartPricing
{
    /// <summary>
    /// Reparte el descuento de un cupón entre las líneas elegibles, con el método del mayor resto: cada línea recibe su parte entera
    /// y los centavos que faltan van a las de mayor resto, y a igual resto a la de menor identificador. La suma siempre es el
    /// descuento total (misma regla que <c>FU_Coupons_DiscountCalculation</c>).
    /// </summary>
    public static DiscountAllocation Allocate(IReadOnlyList<PricedLine> lines, CouponTerms coupon)
    {
        var weights = lines.Select(line => line.IsEligible ? line.LineCents : 0).ToArray();
        var eligible = weights.Sum();
        var total = coupon.Type == CouponType.Percentage
            ? HalfEven.Divide(checked(eligible * coupon.ValueUnits), 10000)
            : Math.Min(coupon.ValueUnits, eligible);

        if (eligible == 0)
        {
            return new DiscountAllocation(total, eligible, [.. lines.Select(line => new LineDiscount(line.Id, 0))]);
        }

        var shares = lines
            .Select((line, index) =>
            {
                var product = checked(total * weights[index]);
                return (line.Id, Floor: product / eligible, Remainder: product % eligible);
            })
            .ToList();

        var missing = total - shares.Sum(share => share.Floor);
        var extra = shares
            .OrderByDescending(share => share.Remainder)
            .ThenBy(share => share.Id)
            .Take((int)missing)
            .Select(share => share.Id)
            .ToHashSet();

        return new DiscountAllocation(
            total,
            eligible,
            [.. shares.Select(share => new LineDiscount(share.Id, share.Floor + (extra.Contains(share.Id) ? 1 : 0)))]);
    }

    /// <summary>
    /// Los importes de un carrito, con la misma regla que <c>FU_Cart_Totals</c>: el subtotal, el descuento si el cupón vale, el total
    /// sin bajar de cero y el IVA que ya trae incluido el precio. Sin cupón (<paramref name="coupon"/> nulo) no hay descuento.
    /// </summary>
    public static CartTotals Price(IReadOnlyList<PricedLine> lines, CouponTerms? coupon, int customerUses, int vatRate, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(vatRate);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(vatRate, 100);

        var subtotal = lines.Sum(line => line.LineCents);
        var discount = 0L;
        CouponReason? reason = null;
        if (coupon is not null)
        {
            var allocation = Allocate(lines, coupon);
            reason = CouponRules.StatusOf(coupon, customerUses, allocation.EligibleCents, now);
            discount = reason == CouponReason.Valid ? allocation.TotalCents : 0;
        }

        var total = Math.Max(subtotal - discount, 0);
        var vat = VatIncludedIn(total, vatRate);
        return new CartTotals(subtotal, discount, total, vat, total - vat, reason);
    }

    /// <summary>El IVA que ya está dentro de un total (el precio lo incluye, ADR-0008), con redondeo mitad-par.</summary>
    public static long VatIncludedIn(long totalCents, int vatRate) =>
        HalfEven.Divide(checked(totalCents * vatRate), 100 + vatRate);
}
