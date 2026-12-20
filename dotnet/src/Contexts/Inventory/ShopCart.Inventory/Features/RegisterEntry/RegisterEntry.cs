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

namespace ShopCart.Inventory.Features.RegisterEntry;

/// <summary>Unidades que llegaron.</summary>
public sealed record RegisterEntryCommand(int Actor, int VariantId, int Quantity, string Reason);

internal sealed class RegisterEntryHandler(StockWriter writer) : ICommandHandler<RegisterEntryCommand, MovementResponse>
{
    public Task<Result<MovementResponse>> HandleAsync(RegisterEntryCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, token => MoveAsync(command, token), cancellationToken);

    private async Task<Result<MovementResponse>> MoveAsync(RegisterEntryCommand command, CancellationToken token)
    {
        var holder = await writer.LockHolderAsync(command.VariantId, token);
        if (holder is null)
        {
            return Result.Failure<MovementResponse>(InventoryRules.NotFound);
        }

        if ((long)holder.OnHand + command.Quantity > int.MaxValue)
        {
            return Result.Failure<MovementResponse>(InventoryRules.TooMuchStock);
        }

        var movement = await writer.MoveAsync(
            holder, holder.OnHand + command.Quantity, MovementTypes.Entry, command.Reason, command.Actor, token);
        return Result.Success(new MovementResponse(StockWriter.Identifier(movement)));
    }
}

internal static class RegisterEntryEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/inventory/entries", async (
                HttpContext context,
                ICommandHandler<RegisterEntryCommand, MovementResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var variant = body.RequiredId("idVariant");
                var quantity = body.RequiredWhole("quantity", 1);
                var reason = body.RequiredText("reason", 250);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new RegisterEntryCommand(context.ActorId(), variant, quantity, reason), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : InventoryHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminRegisterEntry")
            .WithTags("Inventory")
            .WithSummary("Register units that arrived")
            .Produces<MovementResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
