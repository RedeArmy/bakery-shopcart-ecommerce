using System.Reflection;
using ShopCart.Cart.Domain;
using ShopCart.Payments.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Host.Tests;

public class PaymentKindRulesTests
{
    private static readonly PaymentKindRules Rules = new([new CardKindRule(new Card(false)), new DepositKindRule(), new CashKindRule()]);

    // 12:00 en Guatemala
    private static readonly DateTime Noon = new(2026, 12, 26, 18, 0, 0, DateTimeKind.Utc);

    private static readonly DateOnly Today = new(2026, 12, 26);

    [Fact]
    public void Every_payment_kind_has_its_own_rule()
    {
        var kinds = typeof(PaymentKinds).GetFields(BindingFlags.Public | BindingFlags.Static).Select(field => (string)field.GetRawConstantValue()!);

        Assert.All(kinds, kind => Assert.Equal(kind, Rules.For(kind).Kind));
    }

    [Fact]
    public void A_kind_without_a_rule_is_an_error() => Assert.Throws<InvalidOperationException>(() => Rules.For("Voucher"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_card_is_offered_only_when_the_deployment_has_it(bool offered) =>
        Assert.Equal(offered, ((IPaymentKindRule)new CardKindRule(new Card(offered))).Offered);

    [Fact]
    public void A_deposit_says_why_it_cannot_be_chosen()
    {
        var deposit = new DepositKindRule();
        var settings = new CheckoutSettings();

        Assert.Equal("DELIVERY_DATE_TOO_SOON", deposit.Offer(new PaymentTiming(Today, 1, Noon, settings, true)).Reason);
        Assert.Equal("DEPOSIT_UNAVAILABLE_FOR_DATE", deposit.Offer(new PaymentTiming(Today, 0, Noon, settings, true)).Reason);
        Assert.Equal(new KindOffer(Deadline: Noon.AddHours(12)), deposit.Offer(new PaymentTiming(Today.AddDays(1), 0, Noon, settings, true)));
    }

    [Fact]
    public void A_deposit_needs_an_account_to_deposit_into()
    {
        var timing = new PaymentTiming(Today.AddDays(1), 0, Noon, new CheckoutSettings(), false);

        Assert.Equal("DEPOSIT_UNAVAILABLE_NO_ACCOUNT", new DepositKindRule().Offer(timing).Reason);
        Assert.False(new DepositKindRule().Deadline(timing).IsSuccess);
        Assert.True(new CashKindRule().Deadline(timing).IsSuccess);
    }

    private sealed class Card(bool offered) : ICardAvailability
    {
        public bool Offered => offered;
    }
}
