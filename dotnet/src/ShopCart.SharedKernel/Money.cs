using System.Globalization;

namespace ShopCart.SharedKernel;

/// <summary>
/// Importe en quetzales guardado como centavos enteros: nunca decimal flotante ni redondeo implícito (ADR-0019).
/// La API lo expone como texto decimal con dos decimales (ADR-0020).
/// </summary>
public readonly record struct Money
{
    private Money(long cents) => Cents = cents;

    public static Money Zero => new(0);

    public long Cents { get; }

    public static Money FromCents(long cents)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cents);
        return new Money(cents);
    }

    public static bool TryParse(string? text, out Money money)
    {
        money = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var dot = text.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || text.Length - dot - 1 != 2)
        {
            return false;
        }

        var digits = string.Concat(text.AsSpan(0, dot), text.AsSpan(dot + 1));
        if (!digits.All(char.IsAsciiDigit)
            || !long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var cents))
        {
            return false;
        }

        money = new Money(cents);
        return true;
    }

    public static Money operator +(Money left, Money right) => new(checked(left.Cents + right.Cents));

    public Money Times(int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        return new Money(checked(Cents * quantity));
    }

    public Result<Money> Subtract(Money other) =>
        other.Cents > Cents
            ? Result.Failure<Money>(new DomainError("MONEY_NEGATIVE", "An amount cannot go below zero."))
            : Result.Success(new Money(Cents - other.Cents));

    /// <summary>La parte indicada en porcentaje entero, con redondeo mitad-par aplicado una sola vez.</summary>
    public Money Percentage(int percent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percent);
        return new Money(HalfEven.Divide(checked(Cents * percent), 100));
    }

    public override string ToString()
    {
        var whole = Cents / 100;
        var fraction = Cents % 100;
        return string.Create(CultureInfo.InvariantCulture, $"{whole}.{fraction:00}");
    }
}
