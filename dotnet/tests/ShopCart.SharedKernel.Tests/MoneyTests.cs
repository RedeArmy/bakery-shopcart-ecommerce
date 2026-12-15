using Shouldly;

namespace ShopCart.SharedKernel.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("0.00", 0)]
    [InlineData("12.50", 1250)]
    [InlineData("1234.05", 123_405)]
    public void Parses_a_decimal_string_with_two_decimals(string text, long expectedCents)
    {
        Money.TryParse(text, out var money).ShouldBeTrue();
        money.Cents.ShouldBe(expectedCents);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12")]
    [InlineData("12.5")]
    [InlineData("12.505")]
    [InlineData("-1.00")]
    [InlineData("1e3")]
    [InlineData("1,000.00")]
    [InlineData("abc")]
    public void Rejects_anything_that_is_not_a_plain_amount_with_two_decimals(string text)
    {
        Money.TryParse(text, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(0, "0.00")]
    [InlineData(5, "0.05")]
    [InlineData(1250, "12.50")]
    [InlineData(123_405, "1234.05")]
    public void Formats_with_two_decimals_and_a_dot_whatever_the_culture(long cents, string expected)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("es-GT");
            Money.FromCents(cents).ToString().ShouldBe(expected);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Adds_and_multiplies_in_whole_cents()
    {
        (Money.FromCents(1250) + Money.FromCents(5)).Cents.ShouldBe(1255);
        Money.FromCents(1250).Times(3).Cents.ShouldBe(3750);
    }

    [Fact]
    public void Subtracting_more_than_it_holds_is_a_failure_not_an_exception()
    {
        var result = Money.FromCents(100).Subtract(Money.FromCents(101));

        result.IsSuccess.ShouldBeFalse();
        result.Error.Code.ShouldBe("MONEY_NEGATIVE");
    }

    [Fact]
    public void Subtracting_less_than_it_holds_returns_the_difference()
    {
        var result = Money.FromCents(100).Subtract(Money.FromCents(40));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Cents.ShouldBe(60);
    }

    [Fact]
    public void A_negative_amount_cannot_be_built()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => Money.FromCents(-1));
    }

    [Fact]
    public void Takes_a_percentage_rounding_half_even()
    {
        // 10 % de Q1.25 es Q0.125: el empate exacto va al par, Q0.12 (ADR-0019)
        Money.FromCents(125).Percentage(10).Cents.ShouldBe(12);
        Money.FromCents(135).Percentage(10).Cents.ShouldBe(14);
    }
}
