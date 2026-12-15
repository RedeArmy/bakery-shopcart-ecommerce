using System.Text.RegularExpressions;
using Shouldly;

namespace ShopCart.SharedKernel.Tests;

public sealed partial class HalfEvenTests
{
    // Los mismos vectores que la prueba tSQLt y el oráculo de TypeScript: las tres implementaciones deben coincidir
    public static TheoryData<long, long, long> SharedVectors()
    {
        var path = Path.Combine(RepositoryPaths.Root, "db", "tests", "tsqlt", "060_Test_Money.sql");
        var sql = File.ReadAllText(path);
        var block = VectorBlock().Match(sql).Groups[1].Value;
        var data = new TheoryData<long, long, long>();
        foreach (Match match in VectorRow().Matches(block))
        {
            data.Add(
                long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                long.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture),
                long.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture));
        }

        return data;
    }

    [Fact]
    public void The_shared_vectors_are_found()
    {
        SharedVectors().Count.ShouldBeGreaterThanOrEqualTo(20);
    }

    [Theory]
    [MemberData(nameof(SharedVectors))]
    public void Agrees_with_the_SQL_function_and_the_TypeScript_oracle(long numerator, long denominator, long expected)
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

    [GeneratedRegex(@"-- vectors:begin([\s\S]*?)-- vectors:end")]
    private static partial Regex VectorBlock();

    [GeneratedRegex(@"\((\d+), (\d+), (\d+)\)")]
    private static partial Regex VectorRow();
}
