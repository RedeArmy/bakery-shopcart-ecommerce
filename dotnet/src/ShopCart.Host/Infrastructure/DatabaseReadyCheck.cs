using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Disponibilidad: la base responde a una consulta mínima en pocos segundos. Si no, la réplica no debe recibir tráfico, pero tampoco
/// reiniciarse (eso lo decide <c>/health/live</c>, que no toca ninguna dependencia).
/// </summary>
internal sealed class DatabaseReadyCheck(string connectionString) : IHealthCheck
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Limit);
        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(limit.Token);
            await using var command = new SqlCommand("SELECT 1", connection) { CommandTimeout = (int)Limit.TotalSeconds };
            await command.ExecuteScalarAsync(limit.Token);
            return HealthCheckResult.Healthy();
        }
        catch (Exception exception) when (exception is SqlException or OperationCanceledException or InvalidOperationException)
        {
            // Sin detalle hacia fuera: la sonda es pública y el motivo va al registro por la excepción
            return HealthCheckResult.Unhealthy("The database does not answer.", exception);
        }
    }
}
