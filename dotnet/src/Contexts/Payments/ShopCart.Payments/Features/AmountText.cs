using System.Globalization;

namespace ShopCart.Payments.Features;

/// <summary>Un importe de la base como lo publica la API: texto con dos decimales (ADR-0020).</summary>
internal static class AmountText
{
    public static string Of(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}
