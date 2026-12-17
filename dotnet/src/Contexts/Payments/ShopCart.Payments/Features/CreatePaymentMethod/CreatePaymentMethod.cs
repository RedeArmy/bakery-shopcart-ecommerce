using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.CreatePaymentMethod;

public sealed record CreatePaymentMethodCommand(int Actor, string Kind, PaymentMethodDetails Details);

internal sealed class CreatePaymentMethodHandler(PaymentsDbContext database, PaymentMethodWriter writer)
    : ICommandHandler<CreatePaymentMethodCommand, PaymentMethodIdResponse>
{
    private const int NameLength = 60;

    public async Task<Result<PaymentMethodIdResponse>> HandleAsync(CreatePaymentMethodCommand command, CancellationToken cancellationToken)
    {
        var normalised = PaymentMethodRules.Normalise(command.Kind, command.Details);
        if (!normalised.IsSuccess)
        {
            return Result.Failure<PaymentMethodIdResponse>(normalised.Error);
        }

        var details = normalised.Value;
        return await writer.RunAsync(command.Actor, async token =>
        {
            // El identificador no es automático: dos altas simultáneas se serializan con este bloqueo, que dura lo que la transacción
            await database.Database.ExecuteSqlAsync(
                $"DECLARE @r INT; EXEC @r = sp_getapplock @Resource = N'PaymentMethods:Create', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000; IF @r < 0 THROW 50409, 'Another payment method is being created; retry.', 1;",
                token);

            if (await writer.TitleInUseAsync(details.Title, null, token))
            {
                return Result.Failure<PaymentMethodIdResponse>(PaymentMethodRules.TitleInUse);
            }

            var next = (await database.PaymentMethods.MaxAsync(method => (int?)method.Id, token) ?? 0) + 1;
            if (next > byte.MaxValue)
            {
                return Result.Failure<PaymentMethodIdResponse>(PaymentMethodRules.NoFreeIdentifier);
            }

            var row = new PaymentMethodRow
            {
                Id = (byte)next,
                Code = $"{command.Kind.ToUpperInvariant()}_{next}",
                Name = details.Title.Length > NameLength ? details.Title[..NameLength] : details.Title,
                Kind = command.Kind,
                Title = details.Title,
                Description = details.Description,
                AppliesToDelivery = details.AppliesToDelivery,
                AppliesToPickup = details.AppliesToPickup,
                IsActive = true,
            };
            database.PaymentMethods.Add(row);
            writer.Record(command.Actor, row.Id, "Create", null, new
            {
                IDPaymentMethod = row.Id,
                row.Code,
                row.Kind,
                row.Title,
                row.Description,
                row.AppliesToDelivery,
                row.AppliesToPickup,
                row.IsActive,
            });
            return Result.Success(new PaymentMethodIdResponse(row.Id));
        }, cancellationToken);
    }
}

internal static class CreatePaymentMethodEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPost("/", async (
                HttpContext context,
                ICommandHandler<CreatePaymentMethodCommand, PaymentMethodIdResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var details = PaymentMethodHttp.ReadDetails(body);
                var kind = body.RequiredText("kind", 10);
                if (kind is not (PaymentKinds.Deposit or PaymentKinds.Cash))
                {
                    body.Fail("kind", "kind must be Deposit or Cash");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new CreatePaymentMethodCommand(PaymentMethodHttp.Actor(context), kind, details), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : PaymentMethodHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminCreatePaymentMethod")
            .WithTags("PaymentMethods")
            .WithSummary("Add a payment method")
            .Produces<PaymentMethodIdResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
