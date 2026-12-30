using Shouldly;

namespace ShopCart.SharedKernel.Tests;

public sealed class HalfEvenTests
{
    // El numerador, el divisor y el resultado acordado; incluyen los empates exactos y los extremos de Int64
    public static TheoryData<long, long, long> Vectors() => new()
    {
        { 0, 5, 0 },
        { 1, 2, 0 },
        { 3, 2, 2 },
        { 5, 2, 2 },
        { 15, 2, 8 },
        { 25, 10, 2 },
        { 35, 10, 4 },
        { 1, 3, 0 },
        { 2, 3, 1 },
        { 7, 3, 2 },
        { 10, 4, 2 },
        { 14, 4, 4 },
        { 125, 100, 1 },
        { 135, 100, 1 },
        { 10000, 3, 3333 },
        { 24545000, 10000, 2454 },
        { 295092, 112, 2635 },
        { 999999999999999999, 2, 500000000000000000 },
        { 9223372036854775807, 1, 9223372036854775807 },
        { 9223372036854775806, 2, 4611686018427387903 },
        { 5, 1, 5 },
        { 1, 1000000, 0 },
        { 9223372036854775806, 9223372036854775807, 1 },
        { 4611686018427387903, 9223372036854775807, 0 },
    };

    [Theory]
    [MemberData(nameof(Vectors))]
    public void Gives_the_agreed_result_for_every_vector(long numerator, long denominator, long expected)
    {
        HalfEven.Divide(numerator, denominator).ShouldBe(expected);
    }

    [Theory]
    [InlineData(5, 2, 2)]
    [InlineData(7, 2, 4)]
    [InlineData(24_545_000, 10_000, 2_454)]
    public void Rounds_an_exact_tie_to_the_even_integer(long numerator, long denominator, long expected)
    {
        HalfEven.Divide(numerator, denominator).ShouldBe(expected);
    }

    [Fact]
    public void Never_moves_more_than_half_a_unit_from_the_exact_quotient()
    {
        for (long n = 0; n <= 600; n++)
        {
            for (long d = 1; d <= 25; d++)
            {
                var distance = Math.Abs((2 * HalfEven.Divide(n, d) * d) - (2 * n));
                distance.ShouldBeLessThanOrEqualTo(d);
            }
        }
    }

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(1, 0)]
    [InlineData(1, -2)]
    public void Rejects_values_outside_the_domain(long numerator, long denominator)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => HalfEven.Divide(numerator, denominator));
    }
}
