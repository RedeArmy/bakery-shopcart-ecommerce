using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Borra las cuentas de invitado que nunca compraron, con sus tokens, direcciones, carritos y reservas abandonadas (TD-49). Cuáles sobran lo dicen solo las
/// vistas <c>VW_Purge_Guest*</c> (V0084).
/// </summary>
internal sealed partial class GuestAccountPurge(
    IServiceScopeFactory scopes, IConfiguration configuration, ILogger<GuestAccountPurge> log)
    : PurgeJob(configuration, log)
{
    public override Task RunAsync(CancellationToken cancellationToken) => RunAsync(PurgeBatches.Default, cancellationToken);

    public async Task RunAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<SessionDbContext>()
            .RunExclusivelyAsync("Job:PurgeGuestAccounts", () => PurgeAsync(batches, cancellationToken), cancellationToken);
    }

    private async Task PurgeAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SessionDbContext>();
        // Las cuentas se bloquean antes de borrar nada suyo, y las que alguien está usando quedan para la vuelta siguiente
        var purged = await batches.RunAsync(async () => (await database.Database.SqlQuery<int>($"""
            SET NOCOUNT ON; SET XACT_ABORT ON;
            DECLARE @Ids TABLE (Id INT NOT NULL PRIMARY KEY);
            DECLARE @Deleted INT;
            BEGIN TRANSACTION;
            INSERT INTO @Ids (Id)
            SELECT TOP ({batches.Size}) u.IDUser FROM dbo.VW_Purge_GuestAccounts AS v
            INNER LOOP JOIN dbo.Users AS u WITH (UPDLOCK, READPAST, ROWLOCK) ON u.IDUser = v.IDUser;
            DELETE FROM @Ids WHERE Id NOT IN (SELECT IDUser FROM dbo.VW_Purge_GuestAccounts);
            DELETE FROM dbo.VW_Purge_GuestReservationLines
            WHERE IDReservation IN (SELECT IDReservation FROM dbo.VW_Purge_GuestReservations WHERE IDUser IN (SELECT Id FROM @Ids));
            DELETE FROM dbo.VW_Purge_GuestReservations WHERE IDUser IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.VW_Purge_GuestCarts WHERE IDUser IN (SELECT Id FROM @Ids));
            DELETE FROM dbo.VW_Purge_GuestCarts WHERE IDUser IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.VW_Purge_GuestAddresses WHERE IDUser IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.VW_Purge_GuestTokens WHERE IDUser IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.VW_Purge_GuestAccounts WHERE IDUser IN (SELECT Id FROM @Ids);
            SET @Deleted = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @Deleted AS Value;
            """).ToListAsync(cancellationToken))[0]);
        if (purged > 0)
        {
            ShopCartMetrics.PurgedRows.Add(purged, new KeyValuePair<string, object?>("data", "guest_accounts"));
            Purged(log, purged);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} idle guest accounts purged")]
    private static partial void Purged(ILogger logger, int count);
}
