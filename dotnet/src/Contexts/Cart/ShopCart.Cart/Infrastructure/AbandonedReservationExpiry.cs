using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>
/// Devuelve las unidades de las reservas de carritos que nunca confirmaron (antes <c>SP_Inventory_ReleaseExpiredReservations</c>). Las
/// reservas con pedido no se tocan: las gobierna el vencimiento del pago.
/// </summary>
internal sealed partial class AbandonedReservationExpiry(
    IServiceScopeFactory scopes, IClock clock, IConfiguration configuration, ILogger<AbandonedReservationExpiry> log)
    : ExpiryJob(configuration, log)
{
    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<CartDbContext>()
            .RunExclusivelyAsync("Job:ReleaseReservations", () => ReleaseAsync(cancellationToken), cancellationToken);
    }

    private async Task ReleaseAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CartDbContext>();
        var released = await database.ReleaseExpiredReservationsAsync(clock.UtcNow.UtcDateTime, cancellationToken);
        if (released > 0)
        {
            Released(log, released);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} abandoned reservations released")]
    private static partial void Released(ILogger logger, int count);
}
