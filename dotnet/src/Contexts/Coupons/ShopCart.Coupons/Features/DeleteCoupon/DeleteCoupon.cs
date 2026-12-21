using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Coupons.Domain;
using ShopCart.Coupons.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Coupons.Features.DeleteCoupon;

public sealed record DeleteCouponCommand(int Actor, int Id);

/// <summary>
/// Borra por completo un cupón. Es la única operación del sistema que borra una fila de negocio, y por eso es estricta: solo un cupón
/// ya desactivado y que ningún pedido usó ni cita, porque el pedido guarda su descuento congelado y su historial lo nombra. Los
/// carritos que aún lo tenían lo pierden.
/// </summary>
internal sealed class DeleteCouponHandler(CouponsDbContext database, CouponWriter writer)
    : ICommandHandler<DeleteCouponCommand, CouponDeletedResponse>
{
    public Task<Result<CouponDeletedResponse>> HandleAsync(DeleteCouponCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CouponDeletedResponse>(CouponRules.NotFound);
            }

            if (row.IsActive)
            {
                return Result.Failure<CouponDeletedResponse>(CouponRules.StillActive);
            }

            var id = row.Id;
            var usedByAnOrder = await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Orders WHERE IDCoupon = {id}").AnyAsync(token)
                || await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.CouponUsages WHERE IDCoupon = {id}").AnyAsync(token);
            if (usedByAnOrder)
            {
                return Result.Failure<CouponDeletedResponse>(CouponRules.AlreadyUsed);
            }

            // Los carritos son pasajeros: quien lo tenía puesto lo pierde, y ya no daba descuento por estar desactivado
            await database.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Carts SET IDCoupon = NULL WHERE IDCoupon = {id}", token);
            // La bitácora conserva el cupón tal como era (sin las claves nulas, como lo escribía FOR JSON) y la acción es Deactivate
            // porque la restricción de la bitácora no admite otra (decision-log)
            writer.Record(command.Actor, id, "Deactivate", CouponWriter.Snapshot(row, withNulls: false), new { Deleted = true });
            database.Coupons.Remove(row);
            return Result.Success(new CouponDeletedResponse(id, true));
        }, cancellationToken);
}

internal static class DeleteCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/coupons/{id}/permanent", async (
                HttpContext context,
                string id,
                ICommandHandler<DeleteCouponCommand, CouponDeletedResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var coupon) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(new DeleteCouponCommand(context.ActorId(), coupon), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CouponsHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeleteCoupon")
            .WithTags("Coupons")
            .WithSummary("Permanently delete a deactivated coupon that no order used")
            .Produces<CouponDeletedResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
