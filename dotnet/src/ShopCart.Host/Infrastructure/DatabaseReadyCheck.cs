using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Disponibilidad: la base responde en pocos segundos y su esquema es al menos el que este código necesita. Si no, la réplica no debe
/// recibir tráfico, pero tampoco reiniciarse (eso lo decide <c>/health/live</c>, que no toca ninguna dependencia).
/// </summary>
internal sealed partial class DatabaseReadyCheck(string connectionString, ILogger log) : IHealthCheck
{
    /// <summary>
    /// El número de la última migración de la que depende este código. Súbalo al añadir código que dependa de una posterior; una prueba
    /// impide pasarse de la última.
    /// </summary>
    public const int RequiredSchemaVersion = 77;

    public const string Database = "database";
    public const string Schema = "schema";

    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        var database = "down";
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(limit.Token);
            database = "up";

            await using var command = new SqlCommand(
                "SELECT ISNULL(MAX(Number), 0) FROM dbo.SchemaVersion WHERE Type = 'V' AND IsSuccessful = 1", connection)
            {
                CommandTimeout = (int)Limit.TotalSeconds,
            };
            var current = (int)(await command.ExecuteScalarAsync(limit.Token));
            if (current >= RequiredSchemaVersion)
            {
                return HealthCheckResult.Healthy(data: Report(database, "ok"));
            }

            Outdated(log, current, RequiredSchemaVersion);
            return HealthCheckResult.Unhealthy("The schema is behind the application.", data: Report(database, "outdated"));
        }
        catch (Exception exception) when (exception is SqlException or OperationCanceledException or InvalidOperationException)
        {
            // Sin detalle hacia fuera: la sonda es pública y el motivo va al registro por la excepción
            return HealthCheckResult.Unhealthy("The database does not answer.", exception, Report(database, "unknown"));
        }
    }

    private static Dictionary<string, object> Report(string database, string schema) =>
        new() { [Database] = database, [Schema] = schema };

    [LoggerMessage(Level = LogLevel.Error, Message = "The database schema is at {Current} and the application needs {Required}; not ready")]
    private static partial void Outdated(ILogger logger, int current, int required);
}
