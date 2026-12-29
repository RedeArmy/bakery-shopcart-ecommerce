using Microsoft.Data.SqlClient;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Borra las llaves de idempotencia vencidas (antes <c>SP_Idempotency_PurgeExpired</c>), también las que quedaron en proceso: a las 24
/// horas una solicitud está abandonada sin duda. No toma bloqueo: dos réplicas borrando lo vencido no se estorban.
/// </summary>
internal sealed partial class IdempotencyPurge(IConfiguration configuration, IClock clock, ILogger<IdempotencyPurge> log)
    : PurgeJob(configuration, log)
{
    private const int BatchSize = 1000;
    private const int MaximumBatches = 100;

    private readonly IConfiguration _configuration = configuration;

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(DatabaseSettings.ConnectionString(_configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand("DELETE TOP (@Batch) FROM dbo.IdempotentRequests WHERE ExpiresAt <= @Now", connection);
        command.Parameters.AddWithValue("@Batch", BatchSize);
        command.Parameters.AddWithValue("@Now", clock.UtcNow.UtcDateTime);

        var purged = 0;
        var deleted = 1;
        for (var batch = 0; batch < MaximumBatches && deleted > 0; batch++)
        {
            deleted = await command.ExecuteNonQueryAsync(cancellationToken);
            purged += deleted;
        }

        if (purged > 0)
        {
            Purged(log, purged);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} expired idempotency keys purged")]
    private static partial void Purged(ILogger logger, int count);
}
