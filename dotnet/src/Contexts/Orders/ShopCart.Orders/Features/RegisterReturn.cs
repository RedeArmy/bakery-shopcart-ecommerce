using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Orders.Domain;
using ShopCart.Orders.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Orders.Features;

public sealed record ReturnedLine(int LineId, int Quantity);

public sealed record RegisterReturnCommand(int Actor, int OrderId, string Reason, IReadOnlyList<ReturnedLine> Lines);

/// <param name="RefundAmount">El importe como texto de dos decimales (ADR-0020).</param>
public sealed record ReturnRegisteredResponse(int IdReturn, int IdRefund, string RefundAmount);

internal sealed class RegisterReturnHandler(OrderWriter writer, OrderWritesDbContext database)
    : ICommandHandler<RegisterReturnCommand, ReturnRegisteredResponse>
{
    // Roles de la semilla: 2 operador, 3 administrador
    private const byte Operator = 2;
    private const byte Administrator = 3;

    private static readonly AuditSubject Returns = new("Orders", "Return");

    public Task<Result<ReturnRegisteredResponse>> HandleAsync(RegisterReturnCommand command, CancellationToken cancellationToken) =>
        writer.RunAsync(command.Actor, async (role, token) =>
        {
            // Una devolución pasa por la mano de quien recibe la mercadería, no del cliente
            if (role is not (Operator or Administrator))
            {
                return Failed(ReturnRules.NotStaff);
            }

            // El bloqueo del pedido serializa dos devoluciones de la misma línea: la segunda ve lo ya devuelto
            var order = await writer.LockAsync(command.OrderId, token);
            if (order is null)
            {
                return Failed(OrderRules.NotFound);
            }

            if (!OrderActions.For(order.StatusId, order.FulfilmentType, role).Allowed.Contains("Return"))
            {
                return Failed(ReturnRules.NotDelivered);
            }

            var lines = (await database.ReturnableLinesAsync(command.OrderId, token)).ToDictionary(line => line.LineId);
            if (command.Lines.Any(requested => !lines.ContainsKey(requested.LineId)))
            {
                return Failed(ReturnRules.LineNotFound);
            }

            var refunds = new List<(ReturnableLine Line, int Quantity, long Cents)>();
            foreach (var requested in command.Lines)
            {
                var line = lines[requested.LineId];
                var cents = ReturnRules.RefundCents(
                    ToCents(line.LineTotal), line.Quantity, line.ReturnedQuantity, ToCents(line.RefundedAmount), requested.Quantity);
                if (cents is null)
                {
                    return Failed(ReturnRules.QuantityExceeded);
                }

                refunds.Add((line, requested.Quantity, cents.Value));
            }

            if (await writer.LockApprovedPaymentAsync(command.OrderId, token) is not { } payment)
            {
                return Failed(ReturnRules.NoApprovedPayment);
            }

            // Si tras esta devolución no queda ninguna unidad pendiente, el pedido completo quedó devuelto
            var complete = lines.Values.Sum(line => line.Quantity - line.ReturnedQuantity) == refunds.Sum(refund => refund.Quantity);
            var newStatus = complete ? OrderStatuses.Returned : OrderStatuses.PartiallyReturned;
            var total = FromCents(refunds.Sum(refund => refund.Cents));
            var now = writer.Now;

            var returnId = await database.InsertReturnAsync(
                command.OrderId, complete ? "Full" : "Partial", command.Reason, total, command.Actor, now, token);
            foreach (var (line, quantity, cents) in refunds)
            {
                await database.AddReturnLineAsync(returnId, line.LineId, quantity, line.ReturnedQuantity + quantity, FromCents(cents), token);
            }

            var held = refunds
                .GroupBy(refund => refund.Line.HolderId, refund => refund.Quantity * refund.Line.UnitsPerPack)
                .Select(group => new HeldUnits(group.Key, group.Sum()))
                .ToList();
            await writer.RestockAsync(command.OrderId, held, $"Return of order {order.OrderNumber}", command.Actor, now, token);

            var refundReason = $"Return: {command.Reason}";
            var refundId = await database.InsertReturnRefundAsync(
                payment, returnId, total, refundReason.Length > 250 ? refundReason[..250] : refundReason, now, token);

            database.Record(command.Actor, Returns, returnId, "Create", null,
                command.Lines.Select(line => new { idOrderLine = line.LineId, quantity = line.Quantity }).ToList());
            await writer.MoveAsync(command.OrderId, order.StatusId, newStatus, command.Actor, command.Reason, now, token);

            return Result.Success(new ReturnRegisteredResponse(returnId, refundId, total.ToString("F2", CultureInfo.InvariantCulture)));
        }, cancellationToken);

    private static Result<ReturnRegisteredResponse> Failed(DomainError error) => Result.Failure<ReturnRegisteredResponse>(error);

    private static long ToCents(decimal amount) => (long)(amount * 100m);

    // Con dos decimales de escala, como la columna
    private static decimal FromCents(long cents) => new decimal(cents) / 100m;
}

internal static class RegisterReturnEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/admin/orders/{id}/returns", async (
                HttpContext context,
                string id,
                ICommandHandler<RegisterReturnCommand, ReturnRegisteredResponse> handler,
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

                var reason = body.RequiredText("reason", 250);
                var items = body.OptionalList("lines", 100);
                if (items is { Count: 0 } || (items is null && !body.Issues.Any(issue => issue.Path is "lines" or "")))
                {
                    body.Fail("lines", "lines must be a list of 1 to 100 items");
                }

                var lines = (items ?? [])
                    .Select(item => new ReturnedLine(item.RequiredId("idOrderLine"), item.RequiredWhole("quantity", 1, 10_000)))
                    .ToList();
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                if (lines.DistinctBy(line => line.LineId).Count() != lines.Count)
                {
                    return ApiResults.InvalidParameter(context, ReturnRules.RepeatedLine);
                }

                var result = await handler.HandleAsync(new RegisterReturnCommand(context.ActorId(), order, reason, lines), cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : OrderWriteHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(WriteRequests.Policy)
            .RequireIdempotency(required: true)
            .WithName("adminRegisterReturn")
            .WithTags("Orders")
            .WithSummary("Register a full or partial return of a delivered order")
            .Produces<ReturnRegisteredResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);
}
