using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ShopCart.WebKernel;

/// <summary>Las métricas propias del servicio. El Host las exporta con las demás cuando hay un colector.</summary>
public static class ShopCartMetrics
{
    public const string MeterName = "ShopCart";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> JobRuns = Meter.CreateCounter<long>("shopcart.job.runs", "{run}");

    private static readonly Histogram<double> JobDuration = Meter.CreateHistogram<double>("shopcart.job.duration", "s");

    /// <summary>
    /// Lo que un trabajo no pudo hacer sin que la vuelta fallara (un pedido sin cancelar, un cobro sin consultar); la etiqueta <c>job</c>
    /// dice cuál.
    /// </summary>
    public static Counter<long> FailedJobItems { get; } = Meter.CreateCounter<long>("shopcart.job.failed_items", "{item}");

    /// <summary>
    /// Una vuelta de un trabajo de fondo, con cuánto duró desde <paramref name="startedAt"/> (una marca de <see cref="Stopwatch"/>).
    /// Cuenta también la vuelta que no hizo nada porque otra réplica tenía el bloqueo.
    /// </summary>
    public static void RecordRun(string job, bool succeeded, long startedAt)
    {
        var tags = new TagList { { "job", job }, { "outcome", succeeded ? "succeeded" : "failed" } };
        JobRuns.Add(1, tags);
        JobDuration.Record(Stopwatch.GetElapsedTime(startedAt).TotalSeconds, tags);
    }

    /// <summary>Filas (o archivos) que borraron las purgas; la etiqueta <c>data</c> dice de qué.</summary>
    public static Counter<long> PurgedRows { get; } = Meter.CreateCounter<long>("shopcart.purge.deleted", "{row}");

    /// <summary>Carritos de visitante que no se abrieron porque su dirección ya había pasado el tope.</summary>
    public static Counter<long> RefusedCarts { get; } = Meter.CreateCounter<long>("shopcart.cart.refused", "{request}");
}
