using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Borra las familias de tokens de refresco que vencieron hace tiempo (antes parte de <c>SP_Retention_Purge</c>). Una familia se borra
/// entera o no se toca: así no se pierde la detección de reutilización de un token todavía válido.
/// </summary>
internal sealed partial class RefreshTokenPurge(
    IServiceScopeFactory scopes, IClock clock, IConfiguration configuration, ILogger<RefreshTokenPurge> log)
    : PurgeJob(configuration, log)
{
    public override Task RunAsync(CancellationToken cancellationToken) => RunAsync(PurgeBatches.Default, cancellationToken);

    public async Task RunAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<SessionDbContext>()
            .RunExclusivelyAsync("Job:PurgeRefreshTokens", () => PurgeAsync(batches, cancellationToken), cancellationToken);
    }

    private async Task PurgeAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SessionDbContext>();
        var cutoff = await database.RetentionCutoffAsync("RetentionRefreshTokenDays", 30, clock.UtcNow.UtcDateTime, cancellationToken);

        // IDReplacedBy apunta de cada token al que lo reemplazó, que siempre tiene un identificador mayor: borrando en ese orden se va
        // primero quien referencia, también cuando una familia se reparte en varios lotes
        var purged = await batches.RunAsync(() => database.Database.ExecuteSqlAsync($"""
            DELETE FROM dbo.VW_Purge_RefreshTokens
            WHERE IDRefreshToken IN (
              SELECT TOP ({batches.Size}) t.IDRefreshToken
              FROM dbo.RefreshTokens AS t
              WHERE NOT EXISTS (SELECT 1 FROM dbo.RefreshTokens AS u WHERE u.IDFamily = t.IDFamily AND u.ExpiresAt >= {cutoff})
              ORDER BY t.IDRefreshToken)
            """, cancellationToken));
        if (purged > 0)
        {
            Purged(log, purged);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} expired refresh tokens purged")]
    private static partial void Purged(ILogger logger, int count);
}
