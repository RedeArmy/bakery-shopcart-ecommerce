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

namespace ShopCart.Cart.Features.RemoveCoupon;

public sealed record RemoveCouponCommand(int UserId);

internal sealed class RemoveCouponHandler(CartWriter writer, CartReader reader, IClock clock) : ICommandHandler<RemoveCouponCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(RemoveCouponCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        await writer.RemoveCouponAsync(command.UserId, now, cancellationToken);
        var header = await reader.FindAsync(new CartOwner.Account(command.UserId), cancellationToken);
        return Result.Success(CartView.Build(await reader.LoadAsync(header, cancellationToken), now));
    }
}

internal static class RemoveCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapDelete("/cart/coupon", async (
                HttpContext context,
                ICommandHandler<RemoveCouponCommand, CartResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(new RemoveCouponCommand(context.ActorId()), cancellationToken);
                return result.IsSuccess ? Results.Json(result.Value) : CartView.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(limit)
            .RequireIdempotency(required: false)
            .WithName("removeCoupon")
            .WithTags("Cart")
            .WithSummary("Remove the coupon")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized);
}
