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

namespace ShopCart.Cart.Features.SetItem;

public sealed record SetItemCommand(CartOwner Owner, int VariantId, int Quantity, string? Inscription);

internal sealed class SetItemHandler(CartLinesWriter writer, CartReader reader, IClock clock) : ICommandHandler<SetItemCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(SetItemCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var result = await writer.SetItemAsync(command.Owner, command.VariantId, command.Quantity, command.Inscription, now, cancellationToken);
        if (!result.IsSuccess)
        {
            return Result.Failure<CartResponse>(result.Error);
        }

        var header = await reader.FindAsync(command.Owner, cancellationToken);
        return Result.Success(CartView.Build(await reader.LoadAsync(header, cancellationToken), now));
    }
}

internal static class SetItemEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit, int cartsPerHour) =>
        group.MapPut("/cart/items/{variantId}", async (
                HttpContext context,
                string variantId,
                ICommandHandler<SetItemCommand, CartResponse> handler,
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

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var quantity = body.RequiredWhole("quantity", 1, CartRules.MaximumQuantity);
                var inscription = body.OptionalText("inscription", 60);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new SetItemCommand(owner, id, quantity, inscription), cancellationToken);
                return result.IsSuccess ? Results.Json(result.Value) : CartView.Failed(context, result.Error);
            })
            .AllowAnonymousButValidateTheToken()
            .RequireRateLimit(limit)
            .CapCartCreation(cartsPerHour)
            .RequireIdempotency(required: false)
            .WithName("setCartItem")
            .WithTags("Cart")
            .WithSummary("Set the quantity of a variant in the cart")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
