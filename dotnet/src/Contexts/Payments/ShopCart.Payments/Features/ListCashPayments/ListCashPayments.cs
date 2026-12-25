using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListCashPayments;

public sealed record ListCashPaymentsQuery(byte Status, string? Search, int Page, int Size);

public sealed record CashQueueItemResponse(
    int IdPayment,
    int IdOrder,
    string OrderNumber,
    string CustomerName,
    string CustomerEmail,
    string Amount,
    int IdPaymentStatus,
    string StatusName,
    string? PickupBranchName,
    string RequestedDeliveryDate,
    string ExpiresAt,
    string CreatedAt);

/// <summary>Los cobros en efectivo: los pendientes por vencimiento (lo que caduca antes, primero) y el historial del más reciente.</summary>
internal sealed class ListCashPaymentsHandler(PaymentReadsDbContext database)
    : IQueryHandler<ListCashPaymentsQuery, PagedResult<CashQueueItemResponse>>
{
    public const byte Pending = 1;

    public async Task<PagedResult<CashQueueItemResponse>> HandleAsync(ListCashPaymentsQuery query, CancellationToken cancellationToken)
    {
        var (ids, total) = query.Search is null
            ? await PageAsync(query, cancellationToken)
            : await SearchAsync(query, cancellationToken);

        var rows = await (
            from payment in database.Payments
            join order in database.Orders on payment.OrderId equals order.Id
            join buyer in database.Users on order.UserId equals buyer.Id
            join status in database.Statuses on payment.StatusId equals status.Id
            where ids.Contains(payment.Id)
            select new
            {
                payment,
                order.OrderNumber,
                order.PickupBranchName,
                order.RequestedDeliveryDate,
                buyer.FullName,
                buyer.Email,
                StatusName = status.Name,
            }).ToListAsync(cancellationToken);

        var found = rows.ToDictionary(row => row.payment.Id);
        return new PagedResult<CashQueueItemResponse>(
            [.. ids.Where(found.ContainsKey).Select(id => found[id]).Select(row => new CashQueueItemResponse(
                row.payment.Id,
                row.payment.OrderId,
                row.OrderNumber,
                row.FullName,
                row.Email,
                AmountText.Of(row.payment.Amount),
                row.payment.StatusId,
                row.StatusName,
                row.PickupBranchName,
                ApiDates.Day(row.RequestedDeliveryDate),
                ApiDates.Instant(row.payment.ExpiresAt),
                ApiDates.Instant(row.payment.CreatedAt)))],
            query.Page,
            query.Size,
            rows.Count == 0 ? 0 : total);
    }

    private async Task<(List<int> Ids, int Total)> PageAsync(ListCashPaymentsQuery query, CancellationToken cancellationToken)
    {
        var status = query.Status;
        var cash = database.Methods.Where(method => method.Kind == "Cash").Select(method => method.Id);
        var payments = database.Payments.Where(payment => payment.StatusId == status && cash.Contains(payment.MethodId));

        var total = await payments.CountAsync(cancellationToken);
        var ordered = status == Pending
            ? payments.OrderBy(payment => payment.ExpiresAt).ThenBy(payment => payment.Id)
            : payments.OrderByDescending(payment => payment.Id);
        var ids = await ordered
            .Select(payment => payment.Id)
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);
        return (ids, total);
    }

    // La unión por hash lee el pedido y el cliente una vez cada uno, como en la cola de depósitos
    private async Task<(List<int> Ids, int Total)> SearchAsync(ListCashPaymentsQuery query, CancellationToken cancellationToken)
    {
        var search = query.Search;
        var status = query.Status;
        var skip = (query.Page - 1) * (long)query.Size;
        var size = query.Size;

        var total = await database.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value
            FROM dbo.Payments AS p
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE p.IDPaymentStatus = {status}
              AND p.IDPaymentMethod IN (SELECT IDPaymentMethod FROM dbo.PaymentMethods WHERE Kind = N'Cash')
              AND (CHARINDEX({search}, o.OrderNumber) > 0 OR CHARINDEX({search}, u.Email) > 0 OR CHARINDEX({search}, u.FullName) > 0)
            OPTION (RECOMPILE, HASH JOIN)
            """).ToListAsync(cancellationToken);

        var ids = await database.Database.SqlQuery<int>($"""
            SELECT p.IDPayment AS Value
            FROM dbo.Payments AS p
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE p.IDPaymentStatus = {status}
              AND p.IDPaymentMethod IN (SELECT IDPaymentMethod FROM dbo.PaymentMethods WHERE Kind = N'Cash')
              AND (CHARINDEX({search}, o.OrderNumber) > 0 OR CHARINDEX({search}, u.Email) > 0 OR CHARINDEX({search}, u.FullName) > 0)
            ORDER BY CASE WHEN {status} = 1 THEN p.ExpiresAt END ASC,
                     CASE WHEN {status} <> 1 THEN p.IDPayment END DESC,
                     p.IDPayment ASC
            OFFSET {skip} ROWS FETCH NEXT {size} ROWS ONLY
            OPTION (RECOMPILE, HASH JOIN)
            """).ToListAsync(cancellationToken);
        return (ids, total[0]);
    }
}

internal static class ListCashPaymentsEndpoint
{
    private const int MaxSearchLength = 100;
    private static readonly string[] Statuses = ["Pending", "Approved", "Expired"];
    private static readonly byte[] StatusIds = [1, 3, 6];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/admin/payments/cash", async (
                HttpContext context,
                IQueryHandler<ListCashPaymentsQuery, PagedResult<CashQueueItemResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var raw = context.Request.Query;
                var (page, size) = QueryReader.Paging(raw, issues);
                var status = QueryReader.Choice(raw, "status", Statuses, "Pending", issues);
                var search = QueryReader.Text(raw, "search", MaxSearchLength, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var query = new ListCashPaymentsQuery(StatusIds[Array.IndexOf(Statuses, status)], search, page, size);
                return Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .WithName("adminListCashPayments")
            .WithTags("Payments")
            .WithSummary("Cash payments, for the person who collects them in the branch")
            .Produces<PagedResult<CashQueueItemResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
