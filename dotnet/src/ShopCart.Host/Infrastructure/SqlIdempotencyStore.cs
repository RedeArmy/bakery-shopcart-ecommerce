using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Idempotency;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// La tabla <c>IdempotentRequests</c>, con las reglas de <c>SP_Idempotency_*</c> (ADR-0004) llevadas a C# (ADR-0032): Express los sigue
/// usando en sus rutas y ambos comparten la tabla. El SQL va siempre parametrizado.
/// </summary>
internal sealed class SqlIdempotencyStore(IConfiguration configuration, IClock clock) : IIdempotencyStore
{
    // Una solicitud en proceso más antigua que esto se considera abandonada y puede retomarse
    private const int AbandonedAfterSeconds = 60;
    private const int DefaultLifetimeHours = 24;

    private const string Identified = "Scope = @Scope AND Method = @Method AND Route = @Route AND IdempotencyKey = @Key";

    public async Task<IdempotencyBegin> BeginAsync(IdempotencyIdentity identity, string requestHash, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        var hours = await LifetimeHoursAsync(connection, transaction, cancellationToken);
        var stored = await FindAsync(connection, transaction, identity, cancellationToken);
        var (begin, write) = Decide(stored, requestHash, now);
        if (write is not null)
        {
            await using var command = Command(connection, transaction, identity, write);
            command.Parameters.Add("@Hash", SqlDbType.Char, 64).Value = requestHash;
            command.Parameters.Add("@Now", SqlDbType.DateTime2).Value = now;
            command.Parameters.Add("@ExpiresAt", SqlDbType.DateTime2).Value = now.AddHours(hours);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return begin;
    }

    public async Task CompleteAsync(IdempotencyIdentity identity, int httpStatus, string body, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        // Solo se completa lo que sigue en proceso: si otra instancia la retomó y terminó antes, su respuesta es la que cuenta
        await using var command = Command(connection, null, identity,
            $"UPDATE dbo.IdempotentRequests SET Status = N'Completed', HttpStatus = @HttpStatus, ResponseBody = @Body WHERE {Identified} AND Status = N'InProgress'");
        command.Parameters.Add("@HttpStatus", SqlDbType.SmallInt).Value = (short)httpStatus;
        command.Parameters.Add("@Body", SqlDbType.NVarChar, -1).Value = body;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task FailAsync(IdempotencyIdentity identity, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = Command(connection, null, identity,
            $"UPDATE dbo.IdempotentRequests SET Status = N'Failed' WHERE {Identified} AND Status = N'InProgress'");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Qué responder y, si la solicitud se va a ejecutar, con qué sentencia se toma la llave
    private static (IdempotencyBegin Begin, string? Write) Decide(StoredRequest? stored, string requestHash, DateTime now)
    {
        var execute = new IdempotencyBegin(IdempotencyOutcome.Execute);
        if (stored is null)
        {
            return (execute, "INSERT INTO dbo.IdempotentRequests (Scope, Method, Route, IdempotencyKey, RequestHash, Status, CreatedAt, ProcessingStartedAt, ExpiresAt) VALUES (@Scope, @Method, @Route, @Key, @Hash, N'InProgress', @Now, @Now, @ExpiresAt)");
        }

        if (stored.ExpiresAt <= now)
        {
            // Venció y la purga aún no la borró: vale como si no existiera
            return (execute, $"UPDATE dbo.IdempotentRequests SET RequestHash = @Hash, Status = N'InProgress', HttpStatus = NULL, ResponseBody = NULL, CreatedAt = @Now, ProcessingStartedAt = @Now, ExpiresAt = @ExpiresAt WHERE {Identified}");
        }

        if (!string.Equals(stored.Hash, requestHash, StringComparison.OrdinalIgnoreCase))
        {
            return (new IdempotencyBegin(IdempotencyOutcome.Mismatch), null);
        }

        var elapsed = (int)(now - stored.StartedAt).TotalSeconds;
        return stored.Status switch
        {
            "Completed" => (new IdempotencyBegin(IdempotencyOutcome.Replay, stored.HttpStatus, stored.ResponseBody), null),
            "Failed" => (execute, $"UPDATE dbo.IdempotentRequests SET Status = N'InProgress', ProcessingStartedAt = @Now WHERE {Identified}"),
            _ when elapsed >= AbandonedAfterSeconds => (execute, $"UPDATE dbo.IdempotentRequests SET ProcessingStartedAt = @Now WHERE {Identified}"),
            _ => (new IdempotencyBegin(IdempotencyOutcome.InProgress, RetryAfterSeconds: AbandonedAfterSeconds - elapsed), null),
        };
    }

    // UPDLOCK con HOLDLOCK bloquea el rango de la llave, exista o no la fila: dos solicitudes simultáneas no pasan a la vez
    private static async Task<StoredRequest?> FindAsync(SqlConnection connection, SqlTransaction transaction, IdempotencyIdentity identity, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, identity,
            $"SELECT RequestHash, Status, HttpStatus, ResponseBody, ProcessingStartedAt, ExpiresAt FROM dbo.IdempotentRequests WITH (UPDLOCK, HOLDLOCK) WHERE {Identified}");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new StoredRequest(
            reader.GetString(0),
            reader.GetString(1),
            await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetInt16(2),
            await reader.IsDBNullAsync(3, cancellationToken) ? null : reader.GetString(3),
            reader.GetDateTime(4),
            reader.GetDateTime(5));
    }

    private static async Task<int> LifetimeHoursAsync(SqlConnection connection, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT SettingValue FROM dbo.Configuration WHERE SettingKey = N'IdempotencyKeyHours'", connection, transaction);
        return int.TryParse(await command.ExecuteScalarAsync(cancellationToken) as string, CultureInfo.InvariantCulture, out var hours)
            ? hours
            : DefaultLifetimeHours;
    }

    private static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, IdempotencyIdentity identity, string sql)
    {
#pragma warning disable CA2100 // las sentencias son constantes de esta clase; los valores van siempre como parámetros
        var command = new SqlCommand(sql, connection, transaction);
#pragma warning restore CA2100
        command.Parameters.Add("@Scope", SqlDbType.NVarChar, 64).Value = identity.Scope;
        command.Parameters.Add("@Method", SqlDbType.NVarChar, 7).Value = identity.Method;
        command.Parameters.Add("@Route", SqlDbType.NVarChar, 200).Value = identity.Route;
        command.Parameters.Add("@Key", SqlDbType.NVarChar, 64).Value = identity.Key;
        return command;
    }

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(DatabaseSettings.ConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private sealed record StoredRequest(string Hash, string Status, int? HttpStatus, string? ResponseBody, DateTime StartedAt, DateTime ExpiresAt);
}
