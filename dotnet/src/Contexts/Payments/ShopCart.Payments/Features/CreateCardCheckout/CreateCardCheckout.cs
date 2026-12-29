using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Payments.Infrastructure.Cards;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.CreateCardCheckout;

public sealed record CreateCardCheckoutCommand(int UserId, int Order);

/// <summary>openapi.yaml, <c>CardCheckout</c>.</summary>
public sealed record CardCheckoutResponse(int IdPayment, string CheckoutUrl, string ExpiresAt);

/// <summary>El cobro del pago con tarjeta pendiente de un pedido. Pedirlo otra vez devuelve el mismo.</summary>
internal sealed partial class CreateCardCheckoutHandler(
    CardCheckoutWriter writer, CardSettings settings, IServiceProvider services, IClock clock, ILogger<CreateCardCheckoutHandler> log)
    : ICommandHandler<CreateCardCheckoutCommand, CardCheckoutResponse>
{
    private const byte Pending = 1;

    public static readonly DomainError OrderNotFound = new("NOT_FOUND", "Order not found.");
    public static readonly DomainError NotOffered = new("PAYMENT_METHOD_UNAVAILABLE", "Card payments are not available.");
    public static readonly DomainError NothingPending = new("BUSINESS_RULE_VIOLATION", "The order has no pending card payment.");
    public static readonly DomainError Expired = new("RESERVATION_EXPIRED", "The time to pay this order has run out.");
    public static readonly DomainError ProviderFailed = new("PAYMENT_PROVIDER_UNAVAILABLE", "The card provider did not answer. Try again.");

    public async Task<Result<CardCheckoutResponse>> HandleAsync(CreateCardCheckoutCommand command, CancellationToken cancellationToken)
    {
        if (!await writer.OwnsAsync(command.UserId, command.Order, cancellationToken))
        {
            return Failed(OrderNotFound);
        }

        var payment = await writer.FindAsync(command.UserId, command.Order, cancellationToken);
        if (payment is null || payment.StatusId != Pending)
        {
            return Failed(NothingPending);
        }

        // Apagar la tarjeta, en el despliegue o en el método, detiene los cobros nuevos; los pagos ya abiertos siguen su curso
        if (!settings.Offered || !payment.MethodActive)
        {
            return Failed(NotOffered);
        }

        if (payment.ExpiresAt <= clock.UtcNow.UtcDateTime)
        {
            return Failed(Expired);
        }

        // Un cobro ya creado sigue siendo válido aunque el proveedor activo haya cambiado
        if (payment.Url is not null)
        {
            return Success(payment, payment.Url);
        }

        var created = await services.GetRequiredKeyedService<ICardGateway>(settings.Provider).CreateCheckoutAsync(
            new CheckoutRequest(
                payment.PaymentId,
                payment.OrderNumber,
                (long)(payment.Amount * 100),
                payment.ExpiresAt,
                new Uri(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{settings.ShopUrl}/orders/{command.Order}/payment"))),
            cancellationToken);
        if (!created.IsSuccess)
        {
            CheckoutFailed(log, payment.PaymentId, created.Error.Message);
            return Failed(ProviderFailed);
        }

        var checkout = created.Value;
        if (await writer.StoreAsync(command.UserId, payment.PaymentId, settings.Provider, checkout, cancellationToken))
        {
            return Success(payment, checkout.Url);
        }

        // Otra solicitud lo guardó antes, o el pago se canceló mientras respondía el proveedor: en ese caso la dirección no se entrega
        var current = await writer.FindAsync(command.UserId, command.Order, cancellationToken);
        return current is { StatusId: Pending, Url: not null } ? Success(current, current.Url) : Failed(NothingPending);
    }

    private static Result<CardCheckoutResponse> Success(CardPayment payment, string url) =>
        Result.Success(new CardCheckoutResponse(payment.PaymentId, url, ApiDates.Instant(payment.ExpiresAt)));

    private static Result<CardCheckoutResponse> Failed(DomainError error) => Result.Failure<CardCheckoutResponse>(error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The card checkout of payment {PaymentId} could not be created: {Reason}")]
    private static partial void CheckoutFailed(ILogger logger, int paymentId, string reason);
}

internal static class CreateCardCheckoutEndpoint
{
    /// <summary>Cada solicitud sin cobro guardado llama al proveedor.</summary>
    private static readonly RateLimitPolicy Limit = new("card-checkout", 10, TimeSpan.FromMinutes(1), PerAccount: true, Shared: true);

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/orders/{id}/payment/checkout", async (
                HttpContext context,
                string id,
                ICommandHandler<CreateCardCheckoutCommand, CardCheckoutResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var result = await handler.HandleAsync(new CreateCardCheckoutCommand(context.ActorId(), order), cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Ok(result.Value);
                }

                var status = result.Error.Code switch
                {
                    "NOT_FOUND" => StatusCodes.Status404NotFound,
                    "RESERVATION_EXPIRED" => StatusCodes.Status409Conflict,
                    "PAYMENT_PROVIDER_UNAVAILABLE" => StatusCodes.Status502BadGateway,
                    _ => StatusCodes.Status422UnprocessableEntity,
                };
                return ApiResults.Failure(context, status, result.Error.Code, result.Error.Message);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(Limit)
            .RequireIdempotency(required: true)
            .WithName("createCardCheckout")
            .WithTags("Payments")
            .WithSummary("Get the hosted checkout of a pending card payment")
            .Produces<CardCheckoutResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ApiErrorBody>(StatusCodes.Status502BadGateway);
}
