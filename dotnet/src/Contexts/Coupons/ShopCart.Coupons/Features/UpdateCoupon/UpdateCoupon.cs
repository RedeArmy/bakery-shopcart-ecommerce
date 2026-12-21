using System.Text.Json;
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

namespace ShopCart.Coupons.Features.UpdateCoupon;

public sealed record UpdateCouponCommand(int Actor, int Id, CouponDetails Details);

/// <summary>Reemplaza por completo las condiciones del cupón; el código no cambia. Guardar lo mismo no deja entrada en la bitácora.</summary>
internal sealed class UpdateCouponHandler(CouponWriter writer) : ICommandHandler<UpdateCouponCommand, CouponIdResponse>
{
    public async Task<Result<CouponIdResponse>> HandleAsync(UpdateCouponCommand command, CancellationToken cancellationToken)
    {
        if (CouponRules.Validate(command.Details) is { } invalid)
        {
            return Result.Failure<CouponIdResponse>(invalid);
        }

        return await writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<CouponIdResponse>(CouponRules.NotFound);
            }

            var details = command.Details;
            if (details.CategoryId is { } category && !await writer.ActiveCategoryExistsAsync(category, token))
            {
                return Result.Failure<CouponIdResponse>(CouponRules.CategoryNotFound);
            }

            // Un límite por debajo de los usos ya consumidos dejaría el cupón en un estado imposible
            if (details.TotalUsageLimit is { } limit && limit < row.UsageCount)
            {
                return Result.Failure<CouponIdResponse>(CouponRules.LimitBelowUses);
            }

            var previous = JsonSerializer.Serialize(CouponWriter.Snapshot(row));
            row.Type = details.Type;
            row.Value = details.Value;
            row.MinimumAmount = details.MinimumAmount;
            row.StartsAt = details.StartsAt;
            row.EndsAt = details.EndsAt;
            row.TotalUsageLimit = details.TotalUsageLimit;
            row.PerCustomerUsageLimit = details.PerCustomerUsageLimit;
            row.CategoryId = details.CategoryId;
            var current = CouponWriter.Snapshot(row);
            if (previous != JsonSerializer.Serialize(current))
            {
                writer.Record(command.Actor, row.Id, "Update", JsonSerializer.Deserialize<JsonElement>(previous), current);
            }

            return Result.Success(new CouponIdResponse(row.Id));
        }, cancellationToken);
    }
}

internal static class UpdateCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/coupons/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdateCouponCommand, CouponIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var coupon) is { } invalid)
                {
                    return invalid;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = CouponsHttp.ReadDetails(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdateCouponCommand(context.ActorId(), coupon, details), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CouponsHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdateCoupon")
            .WithTags("Coupons")
            .WithSummary("Edit a coupon")
            .Produces<CouponIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
