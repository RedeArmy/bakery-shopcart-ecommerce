using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Cart.Infrastructure;
using ShopCart.Pricing.Domain;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.ApplyCoupon;

public sealed record ApplyCouponCommand(int UserId, string Code);

internal sealed class ApplyCouponHandler(CartWriter writer, IClock clock) : ICommandHandler<ApplyCouponCommand, CartResponse>
{
    public Task<Result<CartResponse>> HandleAsync(ApplyCouponCommand command, CancellationToken cancellationToken) =>
        writer.ApplyCouponAsync(command.UserId, command.Code.Trim().ToUpperInvariant(), clock.UtcNow.UtcDateTime, cancellationToken);
}

internal static class ApplyCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapPost("/cart/coupon", async (
                HttpContext context,
                ICommandHandler<ApplyCouponCommand, CartResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var code = body.RequiredText("code", 30);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new ApplyCouponCommand(context.ActorId(), code), cancellationToken);
                return result.IsSuccess ? Results.Json(result.Value) : CartView.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(limit)
            .RequireIdempotency(required: true)
            .WithName("applyCoupon")
            .WithTags("Cart")
            .WithSummary("Apply a coupon")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
