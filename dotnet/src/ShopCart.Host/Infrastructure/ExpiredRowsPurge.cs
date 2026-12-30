using Microsoft.Data.SqlClient;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Borra por lotes las filas vencidas de una tabla. No toma bloqueo: dos réplicas borrando lo vencido no se estorban.
/// </summary>
/// <param name="statement">El DELETE, con <c>TOP (@Batch)</c> y comparando con <c>@Now</c>.</param>
internal abstract partial class ExpiredRowsPurge(IConfiguration configuration, ApplicationDatabase database, IClock clock, ILogger log, string statement, string what)
    : PurgeJob(configuration, log)
{
    private const int BatchSize = 1000;
    private const int MaximumBatches = 100;

    private readonly ApplicationDatabase _database = database;
    private readonly ILogger _log = log;

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(_database.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(statement, connection);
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
            ShopCartMetrics.PurgedRows.Add(purged, new KeyValuePair<string, object?>("data", what.Replace(' ', '_')));
            Purged(_log, purged, what);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} expired {What} purged")]
    private static partial void Purged(ILogger logger, int count, string what);
}
