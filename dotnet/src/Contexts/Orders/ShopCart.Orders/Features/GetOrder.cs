using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Orders.Domain;
using ShopCart.Orders.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Orders.Features;

/// <param name="Actor">Quien pregunta, siempre del token.</param>
/// <param name="AsStaff">El personal ve cualquier pedido; un cliente, solo los suyos.</param>
public sealed record GetOrderQuery(int Actor, bool AsStaff, int OrderId);

internal sealed class GetOrderHandler(OrdersDbContext database) : IQueryHandler<GetOrderQuery, OrderDetailResponse?>
{
    public async Task<OrderDetailResponse?> HandleAsync(GetOrderQuery query, CancellationToken cancellationToken)
    {
        var id = query.OrderId;
        var actor = query.Actor;
        var asStaff = query.AsStaff;

        // Un pedido ajeno y uno inexistente se responden igual: nadie averigua qué números existen
        var found = await (
            from order in database.Orders
            join buyer in database.Users on order.UserId equals buyer.Id
            join status in database.Statuses on order.StatusId equals status.Id
            where order.Id == id && (asStaff || order.UserId == actor)
            select new { Order = order, buyer.FullName, buyer.Email, StatusName = status.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return null;
        }

        var role = await database.Users.Where(user => user.Id == actor).Select(user => (byte?)user.RoleId).FirstOrDefaultAsync(cancellationToken);
        var lines = await database.Lines.Where(line => line.OrderId == id).OrderBy(line => line.Id).ToListAsync(cancellationToken);
        var head = found.Order;
        var actions = OrderActions.For(head.StatusId, head.FulfilmentType, role);

        return new OrderDetailResponse(
            head.Id,
            head.OrderNumber,
            head.UserId,
            found.FullName,
            found.Email,
            head.StatusId,
            found.StatusName,
            await database.PaymentStatusAsync(id, cancellationToken),
            head.CouponCode,
            head.DeliveryRecipient,
            head.DeliveryPhone,
            head.DeliveryLine1,
            head.DeliveryMunicipality,
            head.DeliveryDepartment,
            ApiDates.Day(head.RequestedDeliveryDate),
            head.FulfilmentType,
            head.BranchId,
            head.PickupBranchName,
            head.PickupBranchAddress,
            head.DeliveryNotes,
            Money.Text(head.Subtotal),
            Money.Text(head.Discount),
            Money.Text(head.Shipping),
            Money.Text(head.Total),
            Money.Text(head.TaxableBase),
            Money.Text(head.Vat),
            ApiDates.Instant(head.CreatedAt),
            ApiDates.Instant(head.PaidAt),
            [.. lines.Select(line => new OrderLineResponse(
                line.Id,
                line.VariantId,
                line.Sku,
                line.ProductName,
                line.Attributes,
                line.Quantity,
                Money.Text(line.UnitPrice),
                Money.Text(line.LineDiscount),
                Money.Text(line.LineTotal),
                line.ReturnedQuantity,
                line.Inscription))],
            await database.HistoryAsync(id, withDetail: true, cancellationToken),
            actions.Allowed,
            actions.OperatorOnly);
    }
}

internal static class GetOrderEndpoint
{
    public static void Map(RouteGroupBuilder group)
    {
        Map(group, "/orders/{id}", asStaff: false, "getOrder", "Own order with lines and history", AccessRoles.Customer);
        Map(group, "/admin/orders/{id}", asStaff: true, "adminGetOrder", "Any order with lines and history", AccessRoles.Operator, AccessRoles.Administrator);
    }

    private static void Map(RouteGroupBuilder group, string path, bool asStaff, string name, string summary, params string[] roles) =>
        group.MapGet(path, async (
                HttpContext context,
                string id,
                IQueryHandler<GetOrderQuery, OrderDetailResponse?> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var found = await handler.HandleAsync(new GetOrderQuery(context.ActorId(), asStaff, order), cancellationToken);
                return found is null ? ApiResults.NotFound(context, "Order not found.") : Results.Ok(found);
            })
            .RequireRoles(roles)
            .WithName(name)
            .WithTags("Orders")
            .WithSummary(summary)
            .Produces<OrderDetailResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
