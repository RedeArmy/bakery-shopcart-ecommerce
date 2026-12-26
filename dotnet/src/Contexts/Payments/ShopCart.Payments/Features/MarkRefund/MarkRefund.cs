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

namespace ShopCart.Payments.Features.MarkRefund;

public sealed record MarkRefundCommand(int Actor, int Refund, string Status, string? ExternalReference);

/// <summary>Lo que devuelve la ruta: el reembolso y cómo quedó.</summary>
public sealed record MarkedRefundResponse(int IdRefund, string Status);

/// <summary>El administrador anota que devolvió el dinero, o que no se pudo.</summary>
internal sealed class MarkRefundHandler(RefundWriter writer, IClock clock) : ICommandHandler<MarkRefundCommand, MarkedRefundResponse>
{
    public async Task<Result<MarkedRefundResponse>> HandleAsync(MarkRefundCommand command, CancellationToken cancellationToken)
    {
        var reference = string.IsNullOrEmpty(command.ExternalReference) ? null : command.ExternalReference;
        if (command.Status == RefundRules.Processed && reference is null)
        {
            return Result.Failure<MarkedRefundResponse>(RefundRules.ReferenceRequired);
        }

        var now = clock.UtcNow.UtcDateTime;
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond));
        var marked = await writer.MarkAsync(command.Actor, command.Refund, command.Status, reference, now, cancellationToken);
        return marked.IsSuccess
            ? Result.Success(new MarkedRefundResponse(marked.Value, command.Status))
            : Result.Failure<MarkedRefundResponse>(marked.Error);
    }
}

internal static class MarkRefundEndpoint
{
    private const int MaxReference = 80;

    public static void Map(RouteGroupBuilder group, RateLimitPolicy write) =>
        group.MapPatch("/admin/refunds/{id}", async (
                HttpContext context,
                string id,
                ICommandHandler<MarkRefundCommand, MarkedRefundResponse> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var refund) is { } failure)
                {
                    return failure;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var status = body.RequiredText("status", MaxReference);
                if (body.Issues.Count == 0 && status is not (RefundRules.Processed or RefundRules.Failed))
                {
                    body.Fail("status", "status must be Processed or Failed");
                }

                var reference = body.OptionalText("externalReference", MaxReference);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new MarkRefundCommand(context.ActorId(), refund, status, reference), cancellationToken);
                if (result.IsSuccess)
                {
                    return Results.Ok(result.Value);
                }

                var code = result.Error.Code switch
                {
                    "NOT_FOUND" => StatusCodes.Status404NotFound,
                    "INVALID_PARAMETER" => StatusCodes.Status400BadRequest,
                    _ => StatusCodes.Status422UnprocessableEntity,
                };
                return ApiResults.Failure(context, code, result.Error.Code, result.Error.Message);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminMarkRefund")
            .WithTags("Payments")
            .WithSummary("Mark a refund as processed or failed")
            .Produces<MarkedRefundResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
