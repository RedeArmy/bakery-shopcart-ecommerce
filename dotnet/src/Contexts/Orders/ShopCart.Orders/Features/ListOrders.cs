using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Orders.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Orders.Features;

/// <summary>Los filtros ya validados. <c>From</c> es inclusivo y <c>To</c> exclusivo, en UTC.</summary>
public sealed record ListOrdersQuery(int Actor, bool AsStaff, int? Status, string? Search, DateTime? From, DateTime? To, int Page, int Size);

internal sealed class ListOrdersHandler(OrdersDbContext database) : IQueryHandler<ListOrdersQuery, PagedResult<OrderSummaryResponse>>
{
    public async Task<PagedResult<OrderSummaryResponse>> HandleAsync(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        var (ids, total) = query.Search is null
            ? await PageAsync(query, cancellationToken)
            : await SearchAsync(query, cancellationToken);

        // Los datos de cada pedido se leen solo para las filas de la página
        var rows = await (
            from order in database.Orders
            join buyer in database.Users on order.UserId equals buyer.Id
            join status in database.Statuses on order.StatusId equals status.Id
            where ids.Contains(order.Id)
            orderby order.Id descending
            select new
            {
                order.Id,
                order.OrderNumber,
                order.UserId,
                buyer.FullName,
                buyer.Email,
                order.StatusId,
                StatusName = status.Name,
                PaymentStatusName = (from payment in database.Payments
                                     join paid in database.PaymentStatuses on payment.StatusId equals paid.Id
                                     where payment.OrderId == order.Id
                                     orderby payment.Id descending
                                     select paid.Name).FirstOrDefault(),
                order.Total,
                ItemCount = database.Lines.Where(line => line.OrderId == order.Id).Sum(line => (int?)line.Quantity),
                order.CreatedAt,
                order.PaidAt,
                order.RequestedDeliveryDate,
            }).ToListAsync(cancellationToken);

        return new PagedResult<OrderSummaryResponse>(
            [.. rows.Select(row => new OrderSummaryResponse(
                row.Id,
                row.OrderNumber,
                row.UserId,
                row.FullName,
                row.Email,
                row.StatusId,
                row.StatusName,
                row.PaymentStatusName,
                Money.Text(row.Total),
                row.ItemCount,
                ApiDates.Instant(row.CreatedAt),
                ApiDates.Instant(row.PaidAt),
                ApiDates.Day(row.RequestedDeliveryDate)))],
            query.Page,
            query.Size,
            // Como el procedimiento: el total viaja en las filas, así que una página vacía informa 0
            rows.Count == 0 ? 0 : total);
    }

    // Sin texto de búsqueda. Cada combinación de filtros es su propia consulta, así que el plan del personal no lo fija un cliente
    private async Task<(List<int> Ids, int Total)> PageAsync(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        var orders = database.Orders.AsQueryable();
        if (!query.AsStaff)
        {
            var actor = query.Actor;
            orders = orders.Where(order => order.UserId == actor);
        }

        if (query.Status is { } status)
        {
            var wanted = (byte)status;
            orders = orders.Where(order => order.StatusId == wanted);
        }

        if (query.From is { } from)
        {
            orders = orders.Where(order => order.CreatedAt >= from);
        }

        if (query.To is { } to)
        {
            orders = orders.Where(order => order.CreatedAt < to);
        }

        var total = await orders.CountAsync(cancellationToken);
        var ids = await orders.OrderByDescending(order => order.Id)
            .Select(order => order.Id)
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);
        return (ids, total);
    }

    // Personal buscando por número de pedido o por correo del cliente, como texto literal. Buscar texto obliga a recorrer los
    // pedidos, y la unión por hash lee las cuentas una vez: sin la sugerencia, el optimizador buscaba la cuenta de cada pedido.
    // Se compara en mayúsculas y byte a byte: con la intercalación de la base, la mayor parte del coste de la búsqueda era comparar texto
    private async Task<(List<int> Ids, int Total)> SearchAsync(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        // Byte a byte, una tilde escrita aparte no es la letra ya tildada: se junta antes de comparar
        var search = query.Search?.Normalize();
        var status = (byte?)query.Status;
        var from = query.From;
        var to = query.To;
        var skip = (query.Page - 1) * (long)query.Size;
        var size = query.Size;

        // Una sola pasada: cada fila de la página trae cuántas cumplen. Una página sin filas no informa total, y arriba ya se cuenta como 0
        var found = await database.Database.SqlQuery<FoundOrder>($"""
            SELECT o.IDOrder AS Id, COUNT(*) OVER () AS Total
            FROM dbo.Orders AS o
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE ({status} IS NULL OR o.IDOrderStatus = {status})
              AND (CHARINDEX(UPPER({search}) COLLATE Latin1_General_100_BIN2, UPPER(o.OrderNumber) COLLATE Latin1_General_100_BIN2) > 0
                OR CHARINDEX(UPPER({search}) COLLATE Latin1_General_100_BIN2, UPPER(u.Email) COLLATE Latin1_General_100_BIN2) > 0)
              AND ({from} IS NULL OR o.CreatedAt >= {from})
              AND ({to} IS NULL OR o.CreatedAt < {to})
            ORDER BY o.IDOrder DESC
            OFFSET {skip} ROWS FETCH NEXT {size} ROWS ONLY
            OPTION (RECOMPILE, HASH JOIN)
            """).ToListAsync(cancellationToken);
        return ([.. found.Select(row => row.Id)], found.Count == 0 ? 0 : found[0].Total);
    }

    private sealed record FoundOrder(int Id, int Total);
}

internal static class ListOrdersEndpoint
{
    private const int MaxSearchLength = 100;
    private const int Statuses = 8;

    public static void Map(RouteGroupBuilder group)
    {
        Map(group, "/orders", asStaff: false, "listOrders", "Own orders", AccessRoles.Customer);
        Map(group, "/admin/orders", asStaff: true, "adminListOrders", "All orders", AccessRoles.Operator, AccessRoles.Administrator);
    }

    private static void Map(RouteGroupBuilder group, string path, bool asStaff, string name, string summary, params string[] roles) =>
        group.MapGet(path, async (
                HttpContext context,
                IQueryHandler<ListOrdersQuery, PagedResult<OrderSummaryResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var raw = context.Request.Query;
                var (page, size) = QueryReader.Paging(raw, issues);
                var status = raw.ContainsKey("status") ? QueryReader.Whole(raw, "status", 1, 1, Statuses, issues) : (int?)null;
                // Los filtros de búsqueda y de fechas son del personal: en las rutas del cliente se ignoran, como antes
                var search = asStaff ? QueryReader.Text(raw, "search", MaxSearchLength, issues) : null;
                var from = asStaff ? QueryReader.Instant(raw, "from", issues) : null;
                var to = asStaff ? QueryReader.Instant(raw, "to", issues) : null;
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                if (from is not null && to is not null && from >= to)
                {
                    return ApiResults.InvalidParameter(context, "From must be before To.");
                }

                var query = new ListOrdersQuery(context.ActorId(), asStaff, status, search, from, to, page, size);
                return Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .RequireRoles(roles)
            .WithName(name)
            .WithTags("Orders")
            .WithSummary(summary)
            .Produces<PagedResult<OrderSummaryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
