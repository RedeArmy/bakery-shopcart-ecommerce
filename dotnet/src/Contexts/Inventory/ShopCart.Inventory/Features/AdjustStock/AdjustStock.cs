using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Inventory.Domain;
using ShopCart.Inventory.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Inventory.Features.AdjustStock;

/// <summary>Las existencias físicas quedan en lo que se contó.</summary>
public sealed record AdjustStockCommand(int Actor, int VariantId, int NewOnHand, string Reason);

internal sealed class AdjustStockHandler(StockWriter writer) : ICommandHandler<AdjustStockCommand, MovementResponse>
{
    public Task<Result<MovementResponse>> HandleAsync(AdjustStockCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, token => MoveAsync(command, token), cancellationToken);

    private async Task<Result<MovementResponse>> MoveAsync(AdjustStockCommand command, CancellationToken token)
    {
        var holder = await writer.LockHolderAsync(command.VariantId, token);
        if (holder is null)
        {
            return Result.Failure<MovementResponse>(InventoryRules.NotFound);
        }

        if (command.NewOnHand < holder.Reserved)
        {
            return Result.Failure<MovementResponse>(InventoryRules.BelowReserved);
        }

        // Contar lo mismo que ya había no es un movimiento
        if (command.NewOnHand == holder.OnHand)
        {
            return Result.Success(new MovementResponse(null));
        }

        var movement = await writer.MoveAsync(holder, command.NewOnHand, MovementTypes.Adjustment, command.Reason, command.Actor, token);
        return Result.Success(new MovementResponse(StockWriter.Identifier(movement)));
    }
}

internal static class AdjustStockEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/inventory/adjustments", async (
                HttpContext context,
                ICommandHandler<AdjustStockCommand, MovementResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var variant = body.RequiredId("idVariant");
                var newOnHand = body.RequiredWhole("newOnHand", 0);
                var reason = body.RequiredText("reason", 250);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new AdjustStockCommand(context.ActorId(), variant, newOnHand, reason), cancellationToken);
                if (!result.IsSuccess)
                {
                    return InventoryHttp.Failed(context, result.Error);
                }

                var status = result.Value.IdMovement is null ? StatusCodes.Status200OK : StatusCodes.Status201Created;
                return Results.Json(result.Value, statusCode: status);
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminAdjustStock")
            .WithTags("Inventory")
            .WithSummary("Set the physical stock to a counted value")
            .Produces<MovementResponse>()
            .Produces<MovementResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
