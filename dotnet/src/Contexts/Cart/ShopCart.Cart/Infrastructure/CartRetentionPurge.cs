using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.WebKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>
/// Borra los carritos de visitante sin actividad y las reservas liberadas o vencidas que nunca fueron un pedido (antes parte de
/// <c>SP_Retention_Purge</c>). Qué se borra y desde cuándo lo dicen solo las vistas <c>VW_Purge_*</c> (V0076); los carritos de cuenta no
/// entran, porque tienen reservas y pedidos que los referencian.
/// </summary>
internal sealed partial class CartRetentionPurge(
    IServiceScopeFactory scopes, IConfiguration configuration, ILogger<CartRetentionPurge> log)
    : PurgeJob(configuration, log)
{
    public override Task RunAsync(CancellationToken cancellationToken) => RunAsync(PurgeBatches.Default, cancellationToken);

    public async Task RunAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<CartDbContext>()
            .RunExclusivelyAsync("Job:PurgeCarts", () => PurgeAsync(batches, cancellationToken), cancellationToken);
    }

    private async Task PurgeAsync(PurgeBatches batches, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CartDbContext>();
        // Las filas se toman con UPDLOCK dentro de la transacción: un visitante que vuelve espera a que termine, en vez de escribir en un
        // carrito a medio borrar; las que alguien está usando se dejan para la vuelta siguiente. Los bloqueos van en la tabla y no en la
        // vista, para que no alcancen a Configuration; LOOP hace que solo se toquen las filas que la vista nombra, y ya bloqueadas se le
        // vuelve a preguntar, porque pudieron cambiar mientras tanto
        var carts = await batches.RunAsync(() => DeleteAsync(database, $"""
            SET NOCOUNT ON; SET XACT_ABORT ON;
            DECLARE @Ids TABLE (Id INT NOT NULL PRIMARY KEY);
            DECLARE @Deleted INT;
            BEGIN TRANSACTION;
            INSERT INTO @Ids (Id)
            SELECT TOP ({batches.Size}) c.IDCart FROM dbo.VW_Purge_Carts AS v
            INNER LOOP JOIN dbo.Carts AS c WITH (UPDLOCK, READPAST, ROWLOCK) ON c.IDCart = v.IDCart;
            DELETE FROM @Ids WHERE Id NOT IN (SELECT IDCart FROM dbo.VW_Purge_Carts);
            DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.VW_Purge_Carts WHERE IDCart IN (SELECT Id FROM @Ids);
            SET @Deleted = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @Deleted AS Value;
            """, cancellationToken));

        var reservations = await batches.RunAsync(() => DeleteAsync(database, $"""
            SET NOCOUNT ON; SET XACT_ABORT ON;
            DECLARE @Ids TABLE (Id INT NOT NULL PRIMARY KEY);
            DECLARE @Deleted INT;
            BEGIN TRANSACTION;
            INSERT INTO @Ids (Id)
            SELECT TOP ({batches.Size}) r.IDReservation FROM dbo.VW_Purge_Reservations AS v
            INNER LOOP JOIN dbo.Reservations AS r WITH (UPDLOCK, READPAST, ROWLOCK) ON r.IDReservation = v.IDReservation;
            DELETE FROM @Ids WHERE Id NOT IN (SELECT IDReservation FROM dbo.VW_Purge_Reservations);
            DELETE FROM dbo.VW_Purge_ReservationLines WHERE IDReservation IN (SELECT Id FROM @Ids);
            DELETE FROM dbo.VW_Purge_Reservations WHERE IDReservation IN (SELECT Id FROM @Ids);
            SET @Deleted = @@ROWCOUNT;
            COMMIT TRANSACTION;
            SELECT @Deleted AS Value;
            """, cancellationToken));

        if (carts + reservations > 0)
        {
            ShopCartMetrics.PurgedRows.Add(carts, new KeyValuePair<string, object?>("data", "guest_carts"));
            ShopCartMetrics.PurgedRows.Add(reservations, new KeyValuePair<string, object?>("data", "reservations"));
            Purged(log, carts, reservations);
        }
    }

    private static async Task<int> DeleteAsync(CartDbContext database, FormattableString batch, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>(batch).ToListAsync(cancellationToken))[0];

    [LoggerMessage(Level = LogLevel.Information, Message = "{Carts} idle guest carts and {Reservations} old reservations purged")]
    private static partial void Purged(ILogger logger, int carts, int reservations);
}
