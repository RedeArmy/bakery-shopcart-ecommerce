using System.Security.Cryptography;
using System.Text;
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

namespace ShopCart.Cart.Features.PlaceOrder;

/// <param name="IdempotencyKey">La llave que envió el cliente, que el filtro ya comprobó.</param>
public sealed record PlaceOrderCommand(
    int UserId,
    string IdempotencyKey,
    int IdReservation,
    string FulfilmentType,
    int? IdAddress,
    int? IdBranch,
    DateOnly? DeliveryDate,
    string? DeliveryNotes,
    int IdPaymentMethod,
    int? IdBankAccount,
    string ClientAddress);

/// <summary>openapi.yaml, <c>CreatedOrder</c>.</summary>
public sealed record CreatedOrderResponse(int IdOrder, int IdPayment, string OrderNumber, string PaymentExpiresAt);

internal sealed class PlaceOrderHandler(CheckoutReader reader, OrderPlacer placer, PaymentKindRules kinds, CashOrderCap cap, IClock clock)
    : ICommandHandler<PlaceOrderCommand, CreatedOrderResponse>
{
    public async Task<Result<CreatedOrderResponse>> HandleAsync(PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        // El panel oculta lo que no se ofrece, pero quien decide es el backend
        var methods = await reader.ActiveMethodsAsync(cancellationToken);
        var method = methods.SingleOrDefault(row => row.Id == command.IdPaymentMethod && row.AppliesTo(command.FulfilmentType));
        var kind = method is null ? null : kinds.For(method.Kind);
        if (method is null || kind is null || !kind.Offered)
        {
            return Failed(CheckoutRules.MethodNotOffered);
        }

        // Una entrega lleva dirección y ninguna sucursal; una recogida lleva sucursal y ninguna dirección
        var isDelivery = command.FulfilmentType == "Delivery";
        if (isDelivery && (command.IdAddress is null || command.IdBranch is not null))
        {
            return Failed(CheckoutRules.DeliveryNeedsAddress);
        }

        if (!isDelivery && (command.IdBranch is null || command.IdAddress is not null))
        {
            return Failed(CheckoutRules.PickupNeedsBranch);
        }

        if (!isDelivery && command.DeliveryNotes is not null)
        {
            return Failed(CheckoutRules.NotesOnlyForDelivery);
        }

        if (kind.HoldsStockUnpaid && !await cap.AllowsAsync(command.ClientAddress, cancellationToken))
        {
            return Failed(CheckoutRules.TooManyCashOrders);
        }

        // A los milisegundos de la columna, para que la respuesta diga lo que se guardó
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var placed = await placer.PlaceAsync(
            new OrderRequest(
                command.UserId,
                command.IdReservation,
                command.FulfilmentType,
                command.IdAddress,
                command.IdBranch,
                command.DeliveryDate,
                command.DeliveryNotes,
                method,
                kind,
                kind.UsesBankAccount ? command.IdBankAccount : null,
                StoredKeyOf(command.UserId, command.IdempotencyKey)),
            now,
            cancellationToken);
        return placed.IsSuccess
            ? Result.Success(new CreatedOrderResponse(
                placed.Value.OrderId, placed.Value.PaymentId, placed.Value.OrderNumber, ApiDates.Instant(placed.Value.PaymentExpiresAt)))
            : Failed(placed.Error);
    }

    /// <summary>
    /// La columna de la llave es única para todos: se mezcla con la cuenta y se resume, de modo que dos personas con la misma llave
    /// no chocan y una llave nunca revela la cuenta. Express la calcula igual para sus reintentos de pago.
    /// </summary>
    public static string StoredKeyOf(int userId, string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{userId}:{key}"))));

    private static Result<CreatedOrderResponse> Failed(DomainError error) => Result.Failure<CreatedOrderResponse>(error);
}

internal static class PlaceOrderEndpoint
{
    /// <summary>Cinco confirmaciones por minuto y cuenta: crear pedidos no es algo que se repita deprisa.</summary>
    private static readonly RateLimitPolicy Limit = new("checkout-confirm", 5, TimeSpan.FromMinutes(1), PerAccount: true, Shared: true);

    private static readonly string[] Fulfilments = ["Delivery", "Pickup"];

    // Llamadas anteriores enviaban el código; se sigue aceptando
    private static readonly string[] LegacyMethods = ["CARD", "BANK_DEPOSIT"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/checkout/confirm", async (
                HttpContext context,
                ICommandHandler<PlaceOrderCommand, CreatedOrderResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var reservation = body.RequiredId("idReservation");
                var fulfilment = body.OptionalChoice("fulfilmentType", Fulfilments) ?? Fulfilments[0];
                var address = body.OptionalId("idAddress");
                var branch = body.OptionalId("idBranch");
                var date = body.OptionalDay("deliveryDate");
                var notes = body.OptionalText("deliveryNotes", 300);
                var method = body.OptionalId("idPaymentMethod");
                var legacy = body.OptionalChoice("method", LegacyMethods);
                var bank = body.OptionalId("idBankAccount");
                var terms = body.OptionalText("termsVersion", 10);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                if (terms != Policies.Version)
                {
                    return ApiResults.Failure(context, StatusCodes.Status422UnprocessableEntity, Policies.NotAccepted.Code, Policies.NotAccepted.Message);
                }

                method ??= legacy is null ? null : Array.IndexOf(LegacyMethods, legacy) + 1;
                if (method is null)
                {
                    return ApiResults.Failure(context, StatusCodes.Status400BadRequest, "VALIDATION_ERROR", "idPaymentMethod is required");
                }

                var result = await handler.HandleAsync(
                    new PlaceOrderCommand(
                        context.ActorId(), context.Request.Headers["Idempotency-Key"].ToString(), reservation, fulfilment, address, branch,
                        date, notes, method.Value, bank, context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CartView.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(Limit)
            .RequireIdempotency(required: true)
            .WithName("confirmCheckout")
            .WithTags("Checkout")
            .WithSummary("Create the order waiting for payment")
            .Produces<CreatedOrderResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
