using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using ShopCart.Platform.Domain;
using ShopCart.WebKernel;

namespace ShopCart.Host.Infrastructure;

internal static class TelemetryConfiguration
{
    /// <summary>
    /// Trazas y métricas con OpenTelemetry. Se exportan por OTLP solo si la variable OTEL_EXPORTER_OTLP_ENDPOINT existe:
    /// sin colector el servicio funciona igual y no intenta conectarse a nada.
    /// </summary>
    public static IServiceCollection AddShopCartTelemetry(this IServiceCollection services, IConfiguration configuration, ServiceIdentity identity)
    {
        var exportToCollector = !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(identity.Name, serviceVersion: identity.Version))
            .WithTracing(tracing =>
            {
                // La petición de contraseñas filtradas lleva en la dirección el prefijo del resumen (ADR-0040): no se traza
                tracing.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation(options => options.FilterHttpRequestMessage = request => request.RequestUri?.Host != "api.pwnedpasswords.com");
                if (exportToCollector)
                {
                    tracing.AddOtlpExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation().AddMeter(ShopCartMetrics.MeterName);
                if (exportToCollector)
                {
                    metrics.AddOtlpExporter();
                }
            });

        _ = telemetry;
        return services;
    }
}
