using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// La red de seguridad del webhook: cada cierto tiempo pregunta por los cobros que siguen sin confirmar. Solo una réplica a la vez, y el
/// fallo de un cobro no detiene a los demás.
/// </summary>
internal sealed partial class CardReconciliation(
    IServiceScopeFactory scopes, CardSettings settings, IClock clock, ILogger<CardReconciliation> log) : BackgroundService
{
    // Un cobro vive lo que la reserva; dos días cubren de sobra un aviso perdido y una caída del servicio
    private const int WindowHours = 48;

    // Lo que se espera es al proveedor: pocas preguntas a la vez acortan la vuelta sin agotar el grupo de conexiones ni abrumarlo
    private const int Concurrency = 4;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.ReconcileEvery is not { } every)
        {
            return;
        }

        using var timer = new PeriodicTimer(every);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await RunAsync(stoppingToken);
                ShopCartMetrics.RecordRun(nameof(CardReconciliation), succeeded: true, started);
            }
#pragma warning disable CA1031 // un fallo de una vuelta se registra y la siguiente lo vuelve a intentar
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                ShopCartMetrics.RecordRun(nameof(CardReconciliation), succeeded: false, started);
                Failed(log, exception);
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<PaymentsDbContext>()
            .RunExclusivelyAsync("Job:ReconcileCards", () => ReconcileAsync(cancellationToken), cancellationToken);
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var since = now.AddHours(-WindowHours);

        // Pendientes, vencidos y cancelados: en los dos últimos el dinero puede haber entrado tarde. Con un reembolso ya abierto, nada.
        // Si hay más de los que caben en una vuelta, el orden al azar evita que alguno se quede sin preguntar nunca
        var charges = await database.Database.SqlQuery<CardCharge>($"""
            SELECT TOP (50) p.IDPayment AS PaymentId, p.IDPaymentStatus AS StatusId, p.Provider, p.ExternalReference AS Reference
            FROM dbo.Payments AS p
            WHERE p.IDPaymentStatus IN (1, 6, 8) AND p.CreatedAt >= {since} AND p.Provider IS NOT NULL AND p.ExternalReference IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM dbo.Refunds AS r WHERE r.IDPayment = p.IDPayment AND r.IDReturn IS NULL
                              AND (r.Status <> N'Failed' OR r.Reason = {ReviewRules.MismatchRefundReason}))
            ORDER BY NEWID()
            """).ToListAsync(cancellationToken);
        await Parallel.ForEachAsync(
            charges.Where(charge => settings.CanRead(charge.Provider)),
            new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = cancellationToken },
            async (charge, cancel) => await CheckAsync(charge, now, cancel));
    }

    // Cada cobro con su ámbito: un DbContext no admite dos operaciones a la vez
    private async Task CheckAsync(CardCharge charge, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var check = scope.ServiceProvider.GetRequiredService<CardPaymentCheck>();
            await check.CheckAsync(charge, new Confirmation(null, "Reconciliation"), now, cancellationToken);
        }
#pragma warning disable CA1031 // el cobro que falla se registra y se vuelve a preguntar en la vuelta siguiente
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            ShopCartMetrics.FailedJobItems.Add(1, new KeyValuePair<string, object?>("job", nameof(CardReconciliation)));
            NotReconciled(log, charge.PaymentId, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The reconciliation of card payments failed")]
    private static partial void Failed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "The card payment {PaymentId} could not be reconciled")]
    private static partial void NotReconciled(ILogger logger, int paymentId, Exception exception);
}
