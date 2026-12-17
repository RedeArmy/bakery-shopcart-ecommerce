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

namespace ShopCart.Payments.Features.DeactivatePaymentMethod;

public sealed record DeactivatePaymentMethodCommand(int Actor, byte Id);

/// <summary>"Eliminar" es desactivar: los pagos ya hechos citan el método y lo conservan. Repetirlo no cambia nada.</summary>
internal sealed class DeactivatePaymentMethodHandler(PaymentMethodWriter writer, IClock clock)
    : ICommandHandler<DeactivatePaymentMethodCommand, PaymentMethodStateResponse>
{
    public Task<Result<PaymentMethodStateResponse>> HandleAsync(DeactivatePaymentMethodCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async token =>
        {
            var row = await writer.LockAsync(command.Id, token);
            if (row is null)
            {
                return Result.Failure<PaymentMethodStateResponse>(PaymentMethodRules.NotFound);
            }

            if (row.Kind == PaymentKinds.Card)
            {
                return Result.Failure<PaymentMethodStateResponse>(PaymentMethodRules.NotManaged);
            }

            if (row.IsActive)
            {
                row.IsActive = false;
                row.UpdatedAt = clock.UtcNow.UtcDateTime;
                writer.Record(command.Actor, row.Id, "Deactivate", new { IsActive = true }, new { IsActive = false });
            }

            return Result.Success(new PaymentMethodStateResponse(row.Id, false));
        }, cancellationToken);
}

internal static class DeactivatePaymentMethodEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapDelete("/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<DeactivatePaymentMethodCommand, PaymentMethodStateResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var (method, failure) = PaymentMethodHttp.Identifier(context, id);
                if (failure is not null)
                {
                    return failure;
                }

                var result = await handler.HandleAsync(new DeactivatePaymentMethodCommand(PaymentMethodHttp.Actor(context), method), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : PaymentMethodHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeactivatePaymentMethod")
            .WithTags("PaymentMethods")
            .WithSummary("Stop offering a payment method")
            .Produces<PaymentMethodStateResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
