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

namespace ShopCart.Coupons.Features.CreateCoupon;

public sealed record CreateCouponCommand(int Actor, string Code, CouponDetails Details);

internal sealed class CreateCouponHandler(CouponsDbContext database, CouponWriter writer)
    : ICommandHandler<CreateCouponCommand, CouponIdResponse>
{
    public async Task<Result<CouponIdResponse>> HandleAsync(CreateCouponCommand command, CancellationToken cancellationToken)
    {
        if (CouponRules.Validate(command.Details) is { } invalid)
        {
            return Result.Failure<CouponIdResponse>(invalid);
        }

        return await writer.RunAsync(command.Actor, async token =>
        {
            var details = command.Details;
            if (details.CategoryId is { } category && !await writer.ActiveCategoryExistsAsync(category, token))
            {
                return Result.Failure<CouponIdResponse>(CouponRules.CategoryNotFound);
            }

            var row = new CouponCreationRow
            {
                Code = command.Code,
                Type = details.Type,
                Value = details.Value,
                MinimumAmount = details.MinimumAmount,
                StartsAt = details.StartsAt,
                EndsAt = details.EndsAt,
                TotalUsageLimit = details.TotalUsageLimit,
                PerCustomerUsageLimit = details.PerCustomerUsageLimit,
                CategoryId = details.CategoryId,
                IsActive = true,
            };
            database.Creations.Add(row);
            // Se guarda ya para conocer el identificador que anota la bitácora. Un código repetido, también uno que solo se
            // distingue por mayúsculas (la colación), lo rechaza el índice único
            if (!await writer.TrySaveAsync(token))
            {
                return Result.Failure<CouponIdResponse>(CouponRules.CodeInUse);
            }

            writer.Record(command.Actor, row.Id, "Create", null, CouponWriter.Snapshot(row));
            return Result.Success(new CouponIdResponse(row.Id));
        }, cancellationToken);
    }
}

internal static class CreateCouponEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/coupons", async (
                HttpContext context,
                ICommandHandler<CreateCouponCommand, CouponIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var code = CouponsHttp.ReadCode(body);
                var details = CouponsHttp.ReadDetails(body);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new CreateCouponCommand(context.ActorId(), code, details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CouponsHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreateCoupon")
            .WithTags("Coupons")
            .WithSummary("Create a coupon")
            .Produces<CouponIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
