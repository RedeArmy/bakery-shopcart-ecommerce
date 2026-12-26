using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ShopCart.Payments.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// La red de seguridad del webhook: cada cierto tiempo pregunta por los cobros que siguen sin confirmar. Con varias réplicas cada una
/// pregunta por su cuenta, y confirmar dos veces no cambia nada.
/// </summary>
internal sealed partial class CardReconciliation(
    IServiceScopeFactory scopes, CardSettings settings, IClock clock, ILogger<CardReconciliation> log) : BackgroundService
{
    // Un cobro vive lo que la reserva; dos días cubren de sobra un aviso perdido y una caída del servicio
    private const int WindowHours = 48;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (settings.ReconcileEvery is not { } every)
        {
            return;
        }

        using var timer = new PeriodicTimer(every);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunAsync(stoppingToken);
            }
#pragma warning disable CA1031 // un fallo de una vuelta se registra y la siguiente lo vuelve a intentar
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                Failed(log, exception);
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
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
        foreach (var charge in charges.Where(charge => settings.CanRead(charge.Provider)))
        {
            var check = scope.ServiceProvider.GetRequiredService<CardPaymentCheck>();
            await check.CheckAsync(charge, new Confirmation(null, "Reconciliation"), now, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The reconciliation of card payments failed")]
    private static partial void Failed(ILogger logger, Exception exception);
}
