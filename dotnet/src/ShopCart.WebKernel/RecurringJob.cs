using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopCart.WebKernel;

/// <summary>
/// Un trabajo de fondo: corre poco después de arrancar y luego cada cierto tiempo contado desde que terminó, así que no se solapa consigo
/// mismo. <c>JOBS_ENABLED=false</c> lo apaga en esta instancia.
/// </summary>
public abstract partial class RecurringJob(IConfiguration configuration, ILogger log) : BackgroundService
{
    protected abstract TimeSpan StartDelay { get; }

    public abstract Task RunAsync(CancellationToken cancellationToken);

    /// <summary>Una vuelta como las del reloj: un fallo se registra en el log y en las métricas, y no se propaga.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            await RunAsync(cancellationToken);
            ShopCartMetrics.RecordRun(GetType().Name, succeeded: true, started);
        }
#pragma warning disable CA1031 // una base caída un minuto no debe detener el trabajo para siempre
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            ShopCartMetrics.RecordRun(GetType().Name, succeeded: false, started);
            Failed(log, GetType().Name, exception);
        }
    }

    /// <summary>Cada cuánto, según la configuración; un valor fuera de rango detiene el arranque.</summary>
    protected abstract TimeSpan Every(IConfiguration settings);

    protected static int WholeNumber(IConfiguration settings, string key, int fallback, int minimum, int maximum)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var configured = settings[key];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return fallback;
        }

        return int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum
            ? value
            : throw new InvalidOperationException($"{key} must be a whole number from {minimum} to {maximum}.");
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        // La configuración se lee antes de la primera espera, para que un valor inválido impida arrancar
        string.Equals(configuration["JOBS_ENABLED"], "false", StringComparison.OrdinalIgnoreCase)
            ? Task.CompletedTask
            : RepeatAsync(Every(configuration), stoppingToken);

    private async Task RepeatAsync(TimeSpan every, CancellationToken stoppingToken)
    {
        await Task.Delay(StartDelay, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);

            await Task.Delay(every, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The job {Job} failed")]
    private static partial void Failed(ILogger logger, string job, Exception exception);
}

/// <summary>Un trabajo de vencimiento: cada <c>JOB_EXPIRE_SECONDS</c> (un minuto).</summary>
public abstract class ExpiryJob(IConfiguration configuration, ILogger log) : RecurringJob(configuration, log)
{
    protected override TimeSpan StartDelay => TimeSpan.FromSeconds(5);

    protected override TimeSpan Every(IConfiguration settings) =>
        TimeSpan.FromSeconds(WholeNumber(settings, "JOB_EXPIRE_SECONDS", fallback: 60, minimum: 10, maximum: 3600));
}

/// <summary>Un trabajo de limpieza: cada <c>JOB_PURGE_HOURS</c> (un día).</summary>
public abstract class PurgeJob(IConfiguration configuration, ILogger log) : RecurringJob(configuration, log)
{
    protected override TimeSpan StartDelay => TimeSpan.FromSeconds(30);

    protected override TimeSpan Every(IConfiguration settings) =>
        TimeSpan.FromHours(WholeNumber(settings, "JOB_PURGE_HOURS", fallback: 24, minimum: 1, maximum: 168));
}
