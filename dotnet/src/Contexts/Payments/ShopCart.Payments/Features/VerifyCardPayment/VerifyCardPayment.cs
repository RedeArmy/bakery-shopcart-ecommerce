using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.Payments.Infrastructure.Cards;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.VerifyCardPayment;

public sealed record VerifyCardPaymentCommand(int UserId, int Order);

/// <summary>openapi.yaml, <c>CardVerification</c>.</summary>
public sealed record CardVerificationResponse(int IdPayment, string Outcome);

/// <summary>Quien vuelve de pagar pide que se compruebe: volver a la tienda no prueba nada, se le pregunta al proveedor.</summary>
internal sealed class VerifyCardPaymentHandler(PaymentsDbContext database, CardPaymentCheck check, CardSettings settings, IClock clock)
    : ICommandHandler<VerifyCardPaymentCommand, CardVerificationResponse>
{
    public static readonly DomainError NothingToCheck = new("BUSINESS_RULE_VIOLATION", "The order has no card checkout to check.");
    public static readonly DomainError ProviderFailed = new("PAYMENT_PROVIDER_UNAVAILABLE", "The card provider did not answer. Try again.");

    public async Task<Result<CardVerificationResponse>> HandleAsync(VerifyCardPaymentCommand command, CancellationToken cancellationToken)
    {
        var owned = (await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Orders WHERE IDOrder = {command.Order} AND IDUser = {command.UserId}")
            .ToListAsync(cancellationToken)).Count > 0;
        if (!owned)
        {
            return Result.Failure<CardVerificationResponse>(new DomainError("NOT_FOUND", "Order not found."));
        }

        var charge = (await database.Database.SqlQuery<CardCharge>($"""
            SELECT TOP (1) p.IDPayment AS PaymentId, p.IDPaymentStatus AS StatusId, p.Provider, p.ExternalReference AS Reference
            FROM dbo.Payments AS p
            WHERE p.IDOrder = {command.Order} AND p.Provider IS NOT NULL AND p.ExternalReference IS NOT NULL
            ORDER BY p.IDPayment DESC
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        if (charge is null || !settings.CanRead(charge.Provider))
        {
            return Result.Failure<CardVerificationResponse>(NothingToCheck);
        }

        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var outcome = await check.CheckAsync(charge, new Confirmation(command.UserId, "Customer"), now, cancellationToken);
        return outcome == CardPaymentCheck.Unavailable
            ? Result.Failure<CardVerificationResponse>(ProviderFailed)
            : Result.Success(new CardVerificationResponse(charge.PaymentId, outcome));
    }
}

internal static class VerifyCardPaymentEndpoint
{
    /// <summary>Cada solicitud sobre un pago sin confirmar llama al proveedor.</summary>
    private static readonly RateLimitPolicy Limit = new("card-verify", 10, TimeSpan.FromMinutes(1), PerAccount: true);

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/orders/{id}/payment/verify", async (
                HttpContext context,
                string id,
                ICommandHandler<VerifyCardPaymentCommand, CardVerificationResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var result = await handler.HandleAsync(new VerifyCardPaymentCommand(context.ActorId(), order), cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Ok(result.Value);
                }

                var status = result.Error.Code switch
                {
                    "NOT_FOUND" => StatusCodes.Status404NotFound,
                    "PAYMENT_PROVIDER_UNAVAILABLE" => StatusCodes.Status502BadGateway,
                    _ => StatusCodes.Status422UnprocessableEntity,
                };
                return ApiResults.Failure(context, status, result.Error.Code, result.Error.Message);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(Limit)
            .RequireIdempotency(required: true)
            .WithName("verifyCardPayment")
            .WithTags("Payments")
            .WithSummary("Ask the card provider whether the payment of an own order was made")
            .Produces<CardVerificationResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ApiErrorBody>(StatusCodes.Status502BadGateway);
}
