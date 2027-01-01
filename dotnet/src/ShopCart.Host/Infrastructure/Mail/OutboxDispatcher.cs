using Microsoft.Data.SqlClient;
using ShopCart.WebKernel;

namespace ShopCart.Host.Infrastructure.Mail;

/// <summary>
/// Envía los avisos pendientes cada <c>JOB_MAIL_SECONDS</c> (30). Primero los toma, sumando un intento y aplazándolos, así que dos
/// réplicas no envían el mismo; uno que falla se reintenta, cada vez más tarde, hasta cinco veces. Si el proceso muere entre enviar y
/// anotarlo, ese correo puede llegar repetido.
/// </summary>
internal sealed partial class OutboxDispatcher(
    IConfiguration configuration, ApplicationDatabase database, MailSettings settings, IMailSender sender, MailComposer composer,
    ILogger<OutboxDispatcher> log) : RecurringJob(configuration, log)
{
    private const int MaxAttempts = 5;

    protected override TimeSpan StartDelay => TimeSpan.FromSeconds(15);

    protected override TimeSpan Every(IConfiguration settings) =>
        TimeSpan.FromSeconds(WholeNumber(settings, "JOB_MAIL_SECONDS", fallback: 30, minimum: 5, maximum: 3600));

    private sealed record Pending(long Id, string Kind, int Reference);

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        foreach (var message in await ClaimAsync(connection, cancellationToken))
        {
            await DeliverAsync(connection, message, cancellationToken);
        }
    }

    private async Task DeliverAsync(SqlConnection connection, Pending message, CancellationToken cancellationToken)
    {
        string? outcome = "NotConfigured";
        if (settings.Enabled)
        {
            try
            {
                foreach (var mail in await composer.ComposeAsync(connection, message.Kind, message.Reference, cancellationToken))
                {
                    await sender.SendAsync(mail, cancellationToken);
                }

                outcome = null;
            }
#pragma warning disable CA1031 // un correo que falla no debe detener los demás
            catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
            {
                // Solo el tipo: el mensaje de un servidor de correo repite la dirección del destinatario
                Failed(log, message.Kind, message.Id, exception.GetType().Name);
                await SettleAsync(connection, message.Id, exception.GetType().Name, sent: false, cancellationToken);
                return;
            }
        }

        await SettleAsync(connection, message.Id, outcome, sent: true, cancellationToken);
    }

    private static async Task<List<Pending>> ClaimAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            """
            UPDATE TOP (20) dbo.Outbox WITH (UPDLOCK, READPAST, ROWLOCK)
            SET Attempts = Attempts + 1, DueAt = DATEADD(MINUTE, POWER(2, Attempts + 1), SYSUTCDATETIME())
            OUTPUT inserted.IDOutbox, inserted.Kind, inserted.Reference
            WHERE SentAt IS NULL AND DueAt <= SYSUTCDATETIME() AND Attempts < @Max
            """, connection);
        command.Parameters.AddWithValue("@Max", MaxAttempts);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var claimed = new List<Pending>();
        while (await reader.ReadAsync(cancellationToken))
        {
            claimed.Add(new Pending(reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2)));
        }

        return claimed;
    }

    private static async Task SettleAsync(SqlConnection connection, long id, string? error, bool sent, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(
            "UPDATE dbo.Outbox SET SentAt = CASE WHEN @Sent = 1 THEN SYSUTCDATETIME() END, LastError = @Error WHERE IDOutbox = @Id", connection);
        command.Parameters.AddWithValue("@Sent", sent);
        command.Parameters.AddWithValue("@Error", (object?)error ?? DBNull.Value);
        command.Parameters.AddWithValue("@Id", id);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The {Kind} notice {Id} was not sent: {Error}")]
    private static partial void Failed(ILogger logger, string kind, long id, string error);
}

/// <summary>Borra los avisos cerrados hace más de treinta días.</summary>
internal sealed class OutboxPurge(IConfiguration configuration, ApplicationDatabase database, ShopCart.SharedKernel.IClock clock, ILogger<OutboxPurge> log)
    : ExpiredRowsPurge(configuration, database, clock, log, "DELETE TOP (@Batch) FROM dbo.VW_Purge_Outbox", "outbox messages");

/// <summary>Borra los enlaces vencidos hace más de un día.</summary>
internal sealed class UserTokenPurge(IConfiguration configuration, ApplicationDatabase database, ShopCart.SharedKernel.IClock clock, ILogger<UserTokenPurge> log)
    : ExpiredRowsPurge(configuration, database, clock, log, "DELETE TOP (@Batch) FROM dbo.VW_Purge_UserTokens", "account links");
