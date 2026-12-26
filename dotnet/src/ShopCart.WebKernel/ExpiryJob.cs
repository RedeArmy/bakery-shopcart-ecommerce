using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ShopCart.WebKernel;

/// <summary>
/// Un trabajo de vencimiento: corre poco después de arrancar y luego cada <c>JOB_EXPIRE_SECONDS</c> contados desde que terminó, así que
/// no se solapa consigo mismo. <c>JOBS_ENABLED=false</c> lo apaga en esta instancia.
/// </summary>
public abstract partial class ExpiryJob(IConfiguration configuration, ILogger log) : BackgroundService
{
    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);

    public abstract Task RunAsync(CancellationToken cancellationToken);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        // La configuración se lee antes de la primera espera: un valor fuera de rango detiene el arranque
        Interval(configuration) is { } every ? RepeatAsync(every, stoppingToken) : Task.CompletedTask;

    private static TimeSpan? Interval(IConfiguration configuration)
    {
        if (string.Equals(configuration["JOBS_ENABLED"], "false", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var configured = configuration["JOB_EXPIRE_SECONDS"];
        var seconds = 60;
        if (!string.IsNullOrWhiteSpace(configured)
            && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 10 or > 3600))
        {
            throw new InvalidOperationException("JOB_EXPIRE_SECONDS must be a whole number of seconds from 10 to 3600.");
        }

        return TimeSpan.FromSeconds(seconds);
    }

    private async Task RepeatAsync(TimeSpan every, CancellationToken stoppingToken)
    {
        await Task.Delay(StartDelay, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(stoppingToken);
            }
#pragma warning disable CA1031 // una base caída un minuto no debe detener el vencimiento para siempre
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                Failed(log, GetType().Name, exception);
            }

            await Task.Delay(every, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The job {Job} failed")]
    private static partial void Failed(ILogger logger, string job, Exception exception);
}
