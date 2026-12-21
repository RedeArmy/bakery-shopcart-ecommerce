using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Coupons.Domain;
using ShopCart.Coupons.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Coupons.Features.DeactivateCoupon;

public sealed record DeactivateCouponCommand(int Actor, int Id);

/// <summary>
/// Retira el cupón; los pedidos que ya lo usaron no cambian porque guardan su descuento. Un carrito que lo tenía deja de recibir el
/// descuento sin que haya que tocarlo. Repetirlo no es un error ni deja otra entrada en la bitácora.
/// </summary>
internal sealed class DeactivateCouponHandler(CouponWriter writer) : ICommandHandler<DeactivateCouponCommand, CouponStateResponse>
{
    public Task<Result<CouponStateResponse>> HandleAsync(DeactivateCouponCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CouponStateResponse>(CouponRules.NotFound);
            }

            if (row.IsActive)
            {
                row.IsActive = false;
                writer.Record(command.Actor, row.Id, "Deactivate", new { IsActive = true }, new { IsActive = false });
            }

            return Result.Success(new CouponStateResponse(row.Id, false));
        }, cancellationToken);
}

internal static class DeactivateCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/coupons/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<DeactivateCouponCommand, CouponStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var coupon) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new DeactivateCouponCommand(context.ActorId(), coupon), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CouponsHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeactivateCoupon")
            .WithTags("Coupons")
            .WithSummary("Deactivate a coupon")
            .Produces<CouponStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
