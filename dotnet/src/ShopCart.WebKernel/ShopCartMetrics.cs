using System.Diagnostics.Metrics;

namespace ShopCart.WebKernel;

/// <summary>Las métricas propias del servicio. El Host las exporta con las demás cuando hay un colector.</summary>
public static class ShopCartMetrics
{
    public const string MeterName = "ShopCart";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>Filas que borraron las purgas; la etiqueta <c>data</c> dice de qué.</summary>
    public static Counter<long> PurgedRows { get; } = Meter.CreateCounter<long>("shopcart.purge.deleted", "{row}");

    /// <summary>Carritos de visitante que no se abrieron porque su dirección ya había pasado el tope.</summary>
    public static Counter<long> RefusedCarts { get; } = Meter.CreateCounter<long>("shopcart.cart.refused", "{request}");
}
