using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.CreateDepositAttempt;

public sealed record CreateDepositAttemptCommand(int UserId, int Order, int? IdBankAccount, string IdempotencyKey);

public sealed record DepositAttemptResponse(int IdPayment, string ExpiresAt);

/// <summary>Después de un rechazo el depósito es terminal: el cliente abre otro intento para el mismo pedido.</summary>
internal sealed class CreateDepositAttemptHandler(DepositWriter writer, IClock clock)
    : ICommandHandler<CreateDepositAttemptCommand, DepositAttemptResponse>
{
    public async Task<Result<DepositAttemptResponse>> HandleAsync(CreateDepositAttemptCommand command, CancellationToken cancellationToken)
    {
        // La columna de la llave es única para todos: se mezcla con la cuenta y se resume, como al crear el pedido
        var storedKey = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{command.UserId}:{command.IdempotencyKey}"))));
        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));

        var opened = await writer.OpenAttemptAsync(command.UserId, command.Order, command.IdBankAccount, storedKey, now, cancellationToken);
        return opened.IsSuccess
            ? Result.Success(new DepositAttemptResponse(opened.Value.PaymentId, ApiDates.Instant(opened.Value.ExpiresAt)))
            : Result.Failure<DepositAttemptResponse>(opened.Error);
    }
}

internal static class CreateDepositAttemptEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapPost("/orders/{id}/payment/attempts", async (
                HttpContext context,
                string id,
                ICommandHandler<CreateDepositAttemptCommand, DepositAttemptResponse> handler,
                CancellationToken cancellationToken) =>
            {
                // El cuerpo es opcional: sin él se repite la cuenta del intento anterior
                int? bankAccount = null;
                if (context.Request.HasJsonContentType())
                {
                    var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                    if (body is null)
                    {
                        return ApiResults.InvalidJson(context);
                    }

                    bankAccount = body.OptionalId("idBankAccount");
                    if (body.Issues.Count > 0)
                    {
                        return ApiResults.ValidationFailed(context, body.Issues);
                    }
                }

                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var result = await handler.HandleAsync(
                    new CreateDepositAttemptCommand(context.ActorId(), order, bankAccount, context.Request.Headers["Idempotency-Key"].ToString()),
                    cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : DepositHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Customer)
            .RequireRateLimit(limit)
            .RequireIdempotency(required: true)
            .WithName("createDepositAttempt")
            .WithTags("Payments")
            .WithSummary("Open another deposit attempt after a rejection")
            .Produces<DepositAttemptResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
