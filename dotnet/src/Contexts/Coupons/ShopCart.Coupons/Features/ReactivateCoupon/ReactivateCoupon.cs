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

namespace ShopCart.Coupons.Features.ReactivateCoupon;

public sealed record ReactivateCouponCommand(int Actor, int Id);

/// <summary>
/// Vuelve a activar el cupón. Sus fechas y sus usos no se tocan: si su vigencia ya pasó, sigue vencido hasta que se edite. Activar
/// uno que ya está activo no cambia nada ni deja entrada en la bitácora.
/// </summary>
internal sealed class ReactivateCouponHandler(CouponWriter writer) : ICommandHandler<ReactivateCouponCommand, CouponStateResponse>
{
    public Task<Result<CouponStateResponse>> HandleAsync(ReactivateCouponCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CouponStateResponse>(CouponRules.NotFound);
            }

            if (!row.IsActive)
            {
                row.IsActive = true;
                writer.Record(command.Actor, row.Id, "StatusChange", new { IsActive = false }, new { IsActive = true });
            }

            return Result.Success(new CouponStateResponse(row.Id, true));
        }, cancellationToken);
}

internal static class ReactivateCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/coupons/{id}/reactivate", async (
                HttpContext context,
                string id,
                ICommandHandler<ReactivateCouponCommand, CouponStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var coupon) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new ReactivateCouponCommand(context.ActorId(), coupon), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CouponsHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminReactivateCoupon")
            .WithTags("Coupons")
            .WithSummary("Reactivate a deactivated coupon")
            .Produces<CouponStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
