using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Borra los comprobantes guardados que ningún pago respalda (ADR-0018): un archivo cuyo registro nunca llegó a la base no le sirve a
/// nadie y guarda datos bancarios.
/// </summary>
internal sealed partial class OrphanProofSweep(
    IServiceScopeFactory scopes, IProofStore proofs, IClock clock, IConfiguration configuration, ILogger<OrphanProofSweep> log)
    : PurgeJob(configuration, log)
{
    // Claves que se preguntan de una vez a la base de datos
    private const int BatchSize = 500;

    // Un huérfano solo aparece si el servicio se cae entre guardar y registrar: muchos a la vez señalan otra cosa, como una base
    // restaurada de una copia anterior o que no es la de este volumen. Entonces no se borra nada y se avisa
    private const int MaximumOrphans = 25;

    // Un archivo recién guardado todavía puede estar esperando su registro
    private static readonly TimeSpan Grace = TimeSpan.FromDays(1);

    protected override TimeSpan StartDelay => TimeSpan.FromSeconds(90);

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<PaymentsDbContext>()
            .RunExclusivelyAsync("Job:SweepProofs", () => SweepAsync(cancellationToken), cancellationToken);
    }

    private async Task SweepAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var orphans = new List<string>();
        var stored = await proofs.KeysOlderThanAsync(clock.UtcNow.UtcDateTime - Grace, cancellationToken);
        foreach (var keys in stored.Chunk(BatchSize))
        {
            var json = JsonSerializer.Serialize(keys);
            var recorded = await database.Database.SqlQuery<string>($"""
                SELECT StorageKey AS Value FROM dbo.PaymentProofs
                WHERE StorageKey IN (SELECT CAST([value] AS NVARCHAR(100)) FROM OPENJSON({json}))
                """).ToListAsync(cancellationToken);
            orphans.AddRange(keys.Except(recorded, StringComparer.OrdinalIgnoreCase));
        }

        if (orphans.Count > MaximumOrphans)
        {
            ShopCartMetrics.FailedJobItems.Add(orphans.Count, new KeyValuePair<string, object?>("job", nameof(OrphanProofSweep)));
            TooMany(log, orphans.Count);
            return;
        }

        foreach (var key in orphans)
        {
            await proofs.RemoveAsync(key, cancellationToken);
        }

        if (orphans.Count > 0)
        {
            ShopCartMetrics.PurgedRows.Add(orphans.Count, new KeyValuePair<string, object?>("data", "orphan_proofs"));
            Removed(log, orphans.Count);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} payment proofs without a record removed")]
    private static partial void Removed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "{Count} payment proofs have no record and none was removed; check that the database matches the store")]
    private static partial void TooMany(ILogger logger, int count);
}
