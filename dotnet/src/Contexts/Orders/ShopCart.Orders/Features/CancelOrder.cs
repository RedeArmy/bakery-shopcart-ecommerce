using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Orders.Domain;
using ShopCart.Orders.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Orders.Features;

/// <param name="Reason">Lo que escribió quien cancela; sin texto se anota quién fue.</param>
public sealed record CancelOrderCommand(int Actor, int OrderId, string? Reason);

internal sealed class CancelOrderHandler(OrderWriter writer) : ICommandHandler<CancelOrderCommand, bool>
{
    // Roles de la semilla: 1 cliente; 2 y 3, el personal
    private const byte Customer = 1;

    public Task<Result<bool>> HandleAsync(CancelOrderCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async (role, token) =>
        {
            if (role is null)
            {
                return Result.Failure<bool>(OrderRules.NotActive);
            }

            // El pedido de otra persona responde igual que uno inexistente; el personal puede cancelar cualquiera
            var order = await writer.LockAsync(command.OrderId, token);
            if (order is null || (role == Customer && order.UserId != command.Actor))
            {
                return Result.Failure<bool>(OrderRules.NotFound);
            }

            // Repetir la cancelación no es un error: el cliente puede pulsar dos veces
            if (order.StatusId == OrderStatuses.Cancelled)
            {
                return Result.Success(false);
            }

            if (!OrderActions.For(order.StatusId, order.FulfilmentType, role).Allowed.Contains("Cancel"))
            {
                return Result.Failure<bool>(OrderRules.CannotCancel);
            }

            var reason = command.Reason ?? (role == Customer ? "Cancelled by the customer" : "Cancelled by staff");
            var now = writer.Now;
            if (order.StatusId == OrderStatuses.PendingPayment)
            {
                await writer.CancelPendingAsync(command.OrderId, reason, role == Customer ? "Customer" : "Operator", command.Actor, now, token);
                return Result.Success(true);
            }

            if (await writer.LockApprovedPaymentAsync(command.OrderId, token) is not { } payment)
            {
                return Result.Failure<bool>(OrderRules.NoApprovedPayment);
            }

            await writer.MoveAsync(command.OrderId, order.StatusId, OrderStatuses.Cancelled, command.Actor, reason, now, token);
            await writer.RestockOrderAsync(command.OrderId, order.OrderNumber, command.Actor, now, token);
            await writer.OpenRefundAsync(payment, reason, now, token);
            return Result.Success(true);
        }, cancellationToken);
}

internal static class CancelOrderEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/orders/{id}/cancel", async (
                HttpContext context,
                string id,
                ICommandHandler<CancelOrderCommand, bool> handler,
                IQueryHandler<GetOrderQuery, OrderDetailResponse?> reader,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                // El motivo es opcional y el cuerpo entero también: sin cuerpo se cancela con el motivo por defecto, como en Express
                string? reason = null;
                if (context.Request.HasJsonContentType() && context.Request.ContentLength is not 0)
                {
                    var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                    if (body is null)
                    {
                        return ApiResults.InvalidJson(context);
                    }

                    reason = body.OptionalTrimmed("reason");
                    if (reason is { Length: 0 or > 250 })
                    {
                        body.Fail("reason", "reason must have between 1 and 250 characters");
                    }

                    if (body.Issues.Count > 0)
                    {
                        return ApiResults.ValidationFailed(context, body.Issues);
                    }
                }

                var actor = context.ActorId();
                var result = await handler.HandleAsync(new CancelOrderCommand(actor, order, reason), cancellationToken);
                if (!result.IsSuccess)
                {
                    return OrderWriteHttp.Failed(context, result.Error);
                }

                var asStaff = context.User.IsInRole(AccessRoles.Operator) || context.User.IsInRole(AccessRoles.Administrator);
                return Results.Ok(await reader.HandleAsync(new GetOrderQuery(actor, asStaff, order), cancellationToken));
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: true)
            .WithName("cancelOrder")
            .WithTags("Orders")
            .WithSummary("Cancel an order before it is dispatched")
            .Produces<OrderDetailResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
