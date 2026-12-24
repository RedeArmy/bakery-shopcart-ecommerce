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

namespace ShopCart.Cart.Features.StartCheckout;

public sealed record StartCheckoutCommand(int UserId);

/// <summary>openapi.yaml, <c>ReservationStarted</c>.</summary>
public sealed record CheckoutStartedResponse(int IdReservation, DateTime ExpiresAt);

internal sealed class StartCheckoutHandler(CartReader reader, ReservationWriter writer, IClock clock)
    : ICommandHandler<StartCheckoutCommand, CheckoutStartedResponse>
{
    public async Task<Result<CheckoutStartedResponse>> HandleAsync(StartCheckoutCommand command, CancellationToken cancellationToken)
    {
        var header = await reader.FindAsync(new CartOwner.Account(command.UserId), cancellationToken);
        var cart = await reader.LoadAsync(header, cancellationToken);
        if (header is null || cart.Lines.Count == 0)
        {
            return Result.Failure<CheckoutStartedResponse>(CheckoutRules.NothingToBuy);
        }

        // Lo que el carrito ya muestra como no disponible no llega a la reserva
        if (cart.Lines.Any(CartView.IsUnavailable))
        {
            return Result.Failure<CheckoutStartedResponse>(CheckoutRules.UnavailableLines);
        }

        // A los milisegundos de la columna, para que la respuesta diga lo que se guardó
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var reserved = await writer.ReserveAsync(command.UserId, header.Id, now, cancellationToken);
        return reserved.IsSuccess
            ? Result.Success(new CheckoutStartedResponse(reserved.Value.Id, reserved.Value.ExpiresAt))
            : Result.Failure<CheckoutStartedResponse>(reserved.Error);
    }
}

internal static class StartCheckoutEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/checkout/start", async (
                HttpContext context,
                ICommandHandler<StartCheckoutCommand, CheckoutStartedResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var result = await handler.HandleAsync(new StartCheckoutCommand(context.ActorId()), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CartView.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: true)
            .WithName("startCheckout")
            .WithTags("Checkout")
            .WithSummary("Reserve the stock of the cart")
            .Produces<CheckoutStartedResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
