using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Borra los webhooks antiguos: la deduplicación solo necesita los recientes (antes parte de <c>SP_Retention_Purge</c>).</summary>
internal sealed partial class WebhookPurge(
    IServiceScopeFactory scopes, IConfiguration configuration, ILogger<WebhookPurge> log)
    : PurgeJob(configuration, log)
{
    public override Task RunAsync(CancellationToken cancellationToken) => RunAsync(PurgeBatches.Default, cancellationToken);

    public async Task RunAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<PaymentsDbContext>()
            .RunExclusivelyAsync("Job:PurgeWebhooks", () => PurgeAsync(batches, cancellationToken), cancellationToken);
    }

    private async Task PurgeAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var purged = await batches.RunAsync(() => database.Database.ExecuteSqlAsync(
            $"DELETE TOP ({batches.Size}) FROM dbo.VW_Purge_ReceivedWebhooks", cancellationToken));
        if (purged > 0)
        {
            ShopCartMetrics.PurgedRows.Add(purged, new KeyValuePair<string, object?>("data", "webhooks"));
            Purged(log, purged);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} old webhooks purged")]
    private static partial void Purged(ILogger logger, int count);
}
