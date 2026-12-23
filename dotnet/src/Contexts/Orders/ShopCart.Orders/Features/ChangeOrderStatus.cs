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

public sealed record ChangeOrderStatusCommand(int Actor, int OrderId, byte NewStatus, string? Comment);

internal sealed class ChangeOrderStatusHandler(OrderWriter writer) : ICommandHandler<ChangeOrderStatusCommand, bool>
{
    private const byte Operator = 2;
    private const byte Administrator = 3;

    public Task<Result<bool>> HandleAsync(ChangeOrderStatusCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async (role, token) =>
        {
            if (role is not (Operator or Administrator))
            {
                return Result.Failure<bool>(OrderRules.NotStaff);
            }

            var order = await writer.LockAsync(command.OrderId, token);
            if (order is null)
            {
                return Result.Failure<bool>(OrderRules.NotFound);
            }

            // Se mira primero con el rol del operador, que toma todos los pasos: si ni así existe, el paso no es de este pedido
            var action = command.NewStatus switch
            {
                OrderStatuses.InPreparation => "Prepare",
                OrderStatuses.Dispatched => "Dispatch",
                _ => "Deliver",
            };
            if (!OrderActions.For(order.StatusId, order.FulfilmentType, Operator).Allowed.Contains(action))
            {
                return Result.Failure<bool>(Refusal(order, command.NewStatus));
            }

            if (!OrderActions.For(order.StatusId, order.FulfilmentType, role).Allowed.Contains(action))
            {
                return Result.Failure<bool>(OrderRules.OnlyOperatorDelivers);
            }

            await writer.MoveAsync(command.OrderId, order.StatusId, command.NewStatus, command.Actor, command.Comment, writer.Now, token);
            return Result.Success(true);
        }, cancellationToken);

    private static DomainError Refusal(LockedOrder order, byte newStatus)
    {
        if (order.StatusId != OrderStatuses.InPreparation)
        {
            return OrderRules.CannotMove;
        }

        var pickup = string.Equals(order.FulfilmentType, "Pickup", StringComparison.OrdinalIgnoreCase);
        return (pickup, newStatus) switch
        {
            (true, OrderStatuses.Dispatched) => OrderRules.PickupNeverDispatched,
            (false, OrderStatuses.Delivered) => OrderRules.DispatchFirst,
            _ => OrderRules.CannotMove,
        };
    }
}

internal static class ChangeOrderStatusEndpoint
{
    // El personal avanza el pedido por nombre; los números de estado son un detalle de la base de datos
    private static readonly string[] Names = ["InPreparation", "Dispatched", "Delivered"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapPatch("/admin/orders/{id}/status", async (
                HttpContext context,
                string id,
                ICommandHandler<ChangeOrderStatusCommand, bool> handler,
                IQueryHandler<GetOrderQuery, OrderDetailResponse?> reader,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var name = body.RequiredChoice("status", Names);
                var comment = body.OptionalText("comment", 250);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var status = (byte)(OrderStatuses.InPreparation + Array.IndexOf(Names, name));
                var actor = context.ActorId();
                var result = await handler.HandleAsync(new ChangeOrderStatusCommand(actor, order, status, comment), cancellationToken);
                if (!result.IsSuccess)
                {
                    return OrderWriteHttp.Failed(context, result.Error);
                }

                return Results.Ok(await reader.HandleAsync(new GetOrderQuery(actor, AsStaff: true, order), cancellationToken));
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: true)
            .WithName("adminChangeOrderStatus")
            .WithTags("Orders")
            .WithSummary("Move an order to preparation, dispatch or delivery")
            .Produces<OrderDetailResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
