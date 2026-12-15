namespace ShopCart.SharedKernel;

/// <summary>
/// División entera redondeada al entero más cercano; en un empate exacto elige el par (ADR-0019).
/// Equivale a dbo.FU_Money_HalfEvenDivision y a divRoundHalfEven de TypeScript: comparten vectores de prueba.
/// </summary>
public static class HalfEven
{
    public static long Divide(long numerator, long denominator)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(numerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);

        var quotient = numerator / denominator;
        var remainder = numerator % denominator;

        // Se compara contra el complemento, igual que en SQL, para no depender del tamaño del divisor
        var complement = denominator - remainder;
        if (remainder > complement)
        {
            return quotient + 1;
        }

        if (remainder < complement)
        {
            return quotient;
        }

        return quotient + (quotient % 2);
    }
}
