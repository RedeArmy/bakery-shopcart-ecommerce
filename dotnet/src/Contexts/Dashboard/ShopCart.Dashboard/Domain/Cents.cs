using ShopCart.SharedKernel;

namespace ShopCart.Dashboard.Domain;

/// <summary>Los importes de los reportes se suman en centavos enteros y viajan como texto con dos decimales (ADR-0019 y ADR-0020).</summary>
internal static class Cents
{
    /// <summary>De un <c>DECIMAL(18,2)</c> a centavos: exacto, porque la columna no tiene más de dos decimales.</summary>
    public static long Of(decimal amount) => decimal.ToInt64(decimal.Round(amount * 100m));

    public static string Text(long cents) => cents < 0 ? "-" + Money.FromCents(-cents) : Money.FromCents(cents).ToString();

    /// <summary>El promedio de lo vendido por pedido, redondeado al centavo con mitad-par; cero si no hubo pedidos.</summary>
    public static long Average(long netCents, int orders) => orders > 0 ? HalfEven.Divide(netCents, orders) : 0;
}
