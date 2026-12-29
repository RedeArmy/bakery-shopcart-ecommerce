using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Cancela los pedidos cuyo pago venció, y los que se quedaron sin un nuevo intento de depósito (antes
/// <c>SP_Payments_ExpirePending</c>). Cada pedido en su transacción: el fallo de uno no detiene a los demás.
/// </summary>
internal sealed partial class UnpaidOrderExpiry(
    IServiceScopeFactory scopes, IClock clock, IConfiguration configuration, ILogger<UnpaidOrderExpiry> log)
    : ExpiryJob(configuration, log)
{
    // Con un atraso enorme, la siguiente vuelta continúa
    private const int BatchSize = 100;
    private const byte Expired = 6;

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<PaymentsDbContext>()
            .RunExclusivelyAsync("Job:ExpirePayments", () => ExpireAsync(cancellationToken), cancellationToken);
    }

    private async Task ExpireAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));

        var unpaid = await database.Database.SqlQuery<int>($"""
            SELECT TOP ({BatchSize}) p.IDOrder AS Value
            FROM dbo.Payments AS p WITH (UPDLOCK, READPAST, ROWLOCK)
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            WHERE p.IDPaymentStatus = 1 AND p.ExpiresAt <= {now} AND o.IDOrderStatus = 1
            ORDER BY p.ExpiresAt, p.IDPayment
            """).ToListAsync(cancellationToken);
        var expired = await CancelEachAsync(database, unpaid, stillUnpaid: true, "Payment window elapsed", now, cancellationToken);

        var abandoned = await database.Database.SqlQuery<int>($"""
            SELECT TOP ({BatchSize - unpaid.Count}) o.IDOrder AS Value
            FROM dbo.Orders AS o
            JOIN dbo.Reservations AS r ON r.IDOrder = o.IDOrder AND r.Status = N'Active'
            WHERE o.IDOrderStatus = 1 AND r.ExpiresAt <= {now}
              AND NOT EXISTS (SELECT 1 FROM dbo.Payments AS p WITH (INDEX(IX_Payments_Order)) WHERE p.IDOrder = o.IDOrder AND p.IDPaymentStatus IN (1, 2))
            ORDER BY r.ExpiresAt, o.IDOrder
            """).ToListAsync(cancellationToken);
        expired += await CancelEachAsync(
            database, abandoned, stillUnpaid: false, "Deposit window elapsed without a new attempt", now, cancellationToken);

        if (expired > 0)
        {
            Cancelled(log, expired);
        }
    }

    private async Task<int> CancelEachAsync(
        PaymentsDbContext database, IReadOnlyList<int> orders, bool stillUnpaid, string reason, DateTime now, CancellationToken cancellationToken)
    {
        var cancelled = 0;
        foreach (var order in orders)
        {
            try
            {
                cancelled += await CancelAsync(database, order, stillUnpaid, reason, now, cancellationToken) ? 1 : 0;
            }
#pragma warning disable CA1031 // el pedido que falla se registra y se reintenta en la vuelta siguiente
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                ShopCartMetrics.FailedJobItems.Add(1, new KeyValuePair<string, object?>("job", nameof(UnpaidOrderExpiry)));
                NotCancelled(log, order, exception);
            }
        }

        return cancelled;
    }

    // Entre la búsqueda y el bloqueo pudo llegar el comprobante o el pago: se vuelve a comprobar ya con el pedido bloqueado
    private static Task<bool> CancelAsync(
        PaymentsDbContext database, int orderId, bool stillUnpaid, string reason, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var pending = await database.Database.SqlQuery<int>(
                    $"SELECT IDOrder AS Value FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {orderId} AND IDOrderStatus = 1")
                .ToListAsync(cancel);
            if (pending.Count == 0)
            {
                return false;
            }

            var open = await database.Database.SqlQuery<OpenPayment>($"""
                SELECT IDPaymentStatus AS StatusId, ExpiresAt FROM dbo.Payments WITH (UPDLOCK, ROWLOCK, INDEX(IX_Payments_Order))
                WHERE IDOrder = {orderId} AND IDPaymentStatus IN (1, 2)
                """).ToListAsync(cancel);
            var due = stillUnpaid ? open.Exists(payment => payment.StatusId == 1 && payment.ExpiresAt <= now) : open.Count == 0;
            if (!due)
            {
                return false;
            }

            await database.CancelPendingOrderAsync(new PendingCancellation(orderId, Expired, reason, "Job", null, now), cancel);
            await database.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return true;
        }, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} unpaid orders expired")]
    private static partial void Cancelled(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The order {OrderId} could not be expired")]
    private static partial void NotCancelled(ILogger logger, int orderId, Exception exception);

    private sealed record OpenPayment(byte StatusId, DateTime? ExpiresAt);
}
