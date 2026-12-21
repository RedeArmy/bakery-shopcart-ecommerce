using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.RemoveItem;

public sealed record RemoveItemCommand(CartOwner Owner, int VariantId);

internal sealed class RemoveItemHandler(CartLinesWriter writer, CartReader reader, IClock clock) : ICommandHandler<RemoveItemCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(RemoveItemCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        await writer.RemoveItemAsync(command.Owner, command.VariantId, now, cancellationToken);
        var header = await reader.FindAsync(command.Owner, cancellationToken);
        return Result.Success(CartView.Build(await reader.LoadAsync(header, cancellationToken), now));
    }
}

internal static class RemoveItemEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapDelete("/cart/items/{variantId}", async (
                HttpContext context,
                string variantId,
                ICommandHandler<RemoveItemCommand, CartResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var (owner, failure) = CartView.OwnerOf(context);
                if (failure is not null)
                {
                    return failure;
                }

                if (owner is null)
                {
                    return CartView.TokenRequired(context);
                }

                if (!int.TryParse(variantId, out var id) || id <= 0)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue("variantId", "The variant identifier must be a positive integer")]);
                }

                var result = await handler.HandleAsync(new RemoveItemCommand(owner, id), cancellationToken);
                return Results.Json(result.Value);
            })
            .AllowAnonymousButValidateTheToken()
            .RequireRateLimit(limit)
            .RequireIdempotency(required: false)
            .WithName("removeCartItem")
            .WithTags("Cart")
            .WithSummary("Remove a variant from the cart")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
