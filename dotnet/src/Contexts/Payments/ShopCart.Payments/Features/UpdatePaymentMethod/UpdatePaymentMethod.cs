using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.UpdatePaymentMethod;

/// <summary><c>IsActive</c> nulo deja el estado como está; con <c>true</c> reactiva un método desactivado.</summary>
public sealed record UpdatePaymentMethodCommand(int Actor, byte Id, PaymentMethodDetails Details, bool? IsActive);

internal sealed class UpdatePaymentMethodHandler(PaymentMethodWriter writer, IClock clock)
    : ICommandHandler<UpdatePaymentMethodCommand, PaymentMethodIdResponse>
{
    private const int NameLength = 60;

    public Task<Result<PaymentMethodIdResponse>> HandleAsync(UpdatePaymentMethodCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<PaymentMethodIdResponse>(PaymentMethodRules.NotFound);
            }

            if (row.Kind == PaymentKinds.Card)
            {
                return Result.Failure<PaymentMethodIdResponse>(PaymentMethodRules.NotManaged);
            }

            var normalised = PaymentMethodRules.Normalise(row.Kind, command.Details);
            if (!normalised.IsSuccess)
            {
                return Result.Failure<PaymentMethodIdResponse>(normalised.Error);
            }

            var details = normalised.Value;
            if (await writer.TitleInUseAsync(details.Title, row.Id, token))
            {
                return Result.Failure<PaymentMethodIdResponse>(PaymentMethodRules.TitleInUse);
            }

            var previous = PaymentMethodWriter.Snapshot(row);
            row.Title = details.Title;
            row.Name = details.Title.Length > NameLength ? details.Title[..NameLength] : details.Title;
            row.Description = details.Description;
            row.AppliesToDelivery = details.AppliesToDelivery;
            row.AppliesToPickup = details.AppliesToPickup;
            row.IsActive = command.IsActive ?? row.IsActive;
            row.UpdatedAt = clock.UtcNow.UtcDateTime;
            writer.Record(command.Actor, row.Id, "Update", previous, PaymentMethodWriter.Snapshot(row));
            return Result.Success(new PaymentMethodIdResponse(row.Id));
        }, cancellationToken);
}

internal static class UpdatePaymentMethodEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPut("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<UpdatePaymentMethodCommand, PaymentMethodIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var (method, failure) = PaymentMethodHttp.Identifier(context, id);
                if (failure is not null)
                {
                    return failure;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = PaymentMethodHttp.ReadDetails(body);
                var isActive = body.OptionalFlag("isActive");
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new UpdatePaymentMethodCommand(PaymentMethodHttp.Actor(context), method, details, isActive), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PaymentMethodHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminUpdatePaymentMethod")
            .WithTags("PaymentMethods")
            .WithSummary("Edit a payment method or reactivate it")
            .Produces<PaymentMethodIdResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
