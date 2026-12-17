using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Branches.Domain;
using ShopCart.Branches.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Branches.Features.DeactivateBranch;

public sealed record DeactivateBranchCommand(int Actor, int Id);

/// <summary>"Eliminar" es desactivar: los pedidos ya hechos citan la sucursal. Repetirlo no cambia nada.</summary>
internal sealed class DeactivateBranchHandler(BranchesDbContext database, BranchWriter writer, IClock clock)
    : ICommandHandler<DeactivateBranchCommand, BranchStateResponse>
{
    public Task<Result<BranchStateResponse>> HandleAsync(DeactivateBranchCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<BranchStateResponse>(BranchRules.NotFound);
            }

            if (row.IsActive)
            {
                // Cerrarla con clientes esperando recoger dejaría pedidos pagados sin dónde entregarse
                if (await database.Orders.AnyAsync(order => order.BranchId == row.Id && BranchRules.OpenOrderStatuses.Contains(order.StatusId), token))
                {
                    return Result.Failure<BranchStateResponse>(BranchRules.HasOpenOrders);
                }

                row.IsActive = false;
                row.UpdatedAt = clock.UtcNow.UtcDateTime;
                writer.Record(command.Actor, row.Id, "Deactivate", new { IsActive = true }, new { IsActive = false });
            }

            return Result.Success(new BranchStateResponse(row.Id, false));
        }, cancellationToken);
}

internal static class DeactivateBranchEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<DeactivateBranchCommand, BranchStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var branch) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new DeactivateBranchCommand(context.ActorId(), branch), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : BranchHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeactivateBranch")
            .WithTags("Branches")
            .WithSummary("Remove a branch by deactivating it")
            .Produces<BranchStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
