using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Ventana fija en <c>dbo.RateLimitWindows</c>, una fila por cliente y política. La clave se guarda como SHA-256: la tabla no necesita
/// direcciones ni cuentas para contar.
/// </summary>
internal sealed class SqlRateLimitStore(IConfiguration configuration) : ISharedRateLimitStore
{
    // UPDLOCK y SERIALIZABLE sobre la clave: dos réplicas que llegan a la vez, haya fila o no, se atienden una tras otra
    private const string HitStatement = """
        SET NOCOUNT ON;
        SET XACT_ABORT ON;
        DECLARE @Hits INT, @Ends DATETIME2(3);
        BEGIN TRANSACTION;
        UPDATE dbo.RateLimitWindows WITH (UPDLOCK, SERIALIZABLE)
        SET @Hits = Hits = CASE WHEN ResetAt > @Now THEN Hits + 1 ELSE 1 END,
            @Ends = ResetAt = CASE WHEN ResetAt > @Now THEN ResetAt ELSE @ResetAt END
        WHERE KeyHash = @KeyHash;
        IF @@ROWCOUNT = 0
        BEGIN
            SELECT @Hits = 1, @Ends = @ResetAt;
            INSERT INTO dbo.RateLimitWindows (KeyHash, Hits, ResetAt) VALUES (@KeyHash, @Hits, @Ends);
        END;
        COMMIT TRANSACTION;
        SELECT @Hits, @Ends;
        """;

    public async Task<RateLimitHit> HitAsync(string key, TimeSpan window, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(DatabaseSettings.ConnectionString(configuration));
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(HitStatement, connection);
        command.Parameters.Add("@KeyHash", System.Data.SqlDbType.Binary, 32).Value = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        command.Parameters.Add("@Now", System.Data.SqlDbType.DateTime2).Value = now.UtcDateTime;
        command.Parameters.Add("@ResetAt", System.Data.SqlDbType.DateTime2).Value = (now + window).UtcDateTime;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new RateLimitHit(reader.GetInt32(0), new DateTimeOffset(reader.GetDateTime(1), TimeSpan.Zero));
    }
}
