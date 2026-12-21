using ShopCart.Pricing.Domain;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Las reglas de precios sin base de datos: casos escritos a mano. La paridad con SQL está en <see cref="PricingParityTests"/>.</summary>
public sealed class PricingRulesTests
{
    private static readonly DateTime Now = new(2030, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

    private static CouponTerms Coupon(
        CouponType type = CouponType.FixedAmount,
        long value = 500,
        long minimum = 0,
        bool active = true,
        int? total = null,
        int used = 0,
        int? perCustomer = null,
        DateTime? starts = null,
        DateTime? ends = null) =>
        new(type, value, minimum, active, starts ?? new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), ends ?? new DateTime(2030, 12, 31, 0, 0, 0, DateTimeKind.Unspecified), total, used, perCustomer);

    private static PricedLine Line(int id, long unit, int quantity = 1, bool eligible = true) => new(id, unit, quantity, eligible);

    [Fact]
    public void The_largest_remainder_gives_the_missing_cents_to_the_biggest_fractions_and_then_to_the_lowest_id()
    {
        // 1,00 de descuento entre tres líneas iguales de 1,00: cada una merece 0,333… y falta un centavo para completar
        var allocation = CartPricing.Allocate([Line(7, 100), Line(3, 100), Line(5, 100)], Coupon(value: 100));

        allocation.TotalCents.ShouldBe(100);
        allocation.Lines.Single(line => line.Id == 3).DiscountCents.ShouldBe(34);
        allocation.Lines.Where(line => line.Id != 3).Select(line => line.DiscountCents).ShouldBe([33L, 33L]);
        allocation.Lines.Sum(line => line.DiscountCents).ShouldBe(100);
    }

    [Fact]
    public void A_fixed_amount_never_discounts_more_than_what_the_coupon_covers()
    {
        var allocation = CartPricing.Allocate([Line(1, 300), Line(2, 900, eligible: false)], Coupon(value: 100000));

        allocation.EligibleCents.ShouldBe(300);
        allocation.TotalCents.ShouldBe(300);
        allocation.Lines.Single(line => line.Id == 2).DiscountCents.ShouldBe(0);
    }

    [Theory]
    [InlineData(1250, 100, 12)] // 12,5 centavos: empate, gana el par (12)
    [InlineData(5000, 1, 0)] // 0,5 centavos: gana el par (0)
    [InlineData(5000, 3, 2)] // 1,5 centavos: gana el par (2)
    [InlineData(10000, 12345, 12345)]
    public void A_percentage_rounds_half_to_even_once(long valueUnits, long cents, long expected)
    {
        var allocation = CartPricing.Allocate([Line(1, cents)], Coupon(CouponType.Percentage, valueUnits));

        allocation.TotalCents.ShouldBe(expected);
    }

    [Fact]
    public void The_total_never_goes_below_zero_and_the_vat_is_what_the_price_already_includes()
    {
        var totals = CartPricing.Price([Line(1, 11200)], coupon: null, customerUses: 0, vatRate: 12, Now);

        totals.SubtotalCents.ShouldBe(11200);
        totals.TotalCents.ShouldBe(11200);
        totals.VatCents.ShouldBe(1200);
        totals.BaseCents.ShouldBe(10000);
        totals.CouponReason.ShouldBeNull();
    }

    [Fact]
    public void A_coupon_that_does_not_apply_discounts_nothing_but_says_why()
    {
        var totals = CartPricing.Price([Line(1, 5000)], Coupon(minimum: 10000), customerUses: 0, vatRate: 12, Now);

        totals.DiscountCents.ShouldBe(0);
        totals.TotalCents.ShouldBe(5000);
        totals.CouponReason.ShouldBe(CouponReason.BelowMinimum);
    }

    [Theory]
    [InlineData(false, 0, 0, CouponReason.Inactive)]
    [InlineData(true, 10, 10, CouponReason.Exhausted)]
    [InlineData(true, 10, 9, CouponReason.Valid)]
    public void The_usage_limits_are_checked_before_the_cart_is(bool active, int limit, int used, CouponReason expected)
    {
        var coupon = Coupon(active: active, total: limit == 0 ? null : limit, used: used);

        CouponRules.StatusOf(coupon, 0, 1000, Now).ShouldBe(expected);
    }

    [Fact]
    public void The_dates_are_inclusive_and_the_customer_limit_counts_the_uses_of_the_person()
    {
        var coupon = Coupon(perCustomer: 2, starts: Now, ends: Now);

        CouponRules.StatusOf(coupon, 1, 1000, Now).ShouldBe(CouponReason.Valid);
        CouponRules.StatusOf(coupon, 2, 1000, Now).ShouldBe(CouponReason.PerCustomerLimit);
        CouponRules.StatusOf(coupon, 0, 1000, Now.AddMilliseconds(-1)).ShouldBe(CouponReason.NotStarted);
        CouponRules.StatusOf(coupon, 0, 1000, Now.AddMilliseconds(1)).ShouldBe(CouponReason.Expired);
        CouponRules.StatusOf(null, 0, 1000, Now).ShouldBe(CouponReason.NotFound);
    }

    [Fact]
    public void Only_a_valid_coupon_has_no_rejection_and_the_others_map_to_a_status()
    {
        CouponRules.RejectionOf(CouponReason.Valid).ShouldBeNull();
        CouponRules.RejectionOf(CouponReason.NotFound)!.Status.ShouldBe(404);
        CouponRules.RejectionOf(CouponReason.Exhausted)!.Status.ShouldBe(409);
        Enum.GetValues<CouponReason>().Where(reason => reason != CouponReason.Valid)
            .ShouldAllBe(reason => CouponRules.RejectionOf(reason) != null);
    }

    [Fact]
    public void A_vat_rate_outside_zero_to_one_hundred_is_refused()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => CartPricing.Price([Line(1, 100)], null, 0, 101, Now));
        Should.Throw<ArgumentOutOfRangeException>(() => CartPricing.Price([Line(1, 100)], null, 0, -1, Now));
    }
}
