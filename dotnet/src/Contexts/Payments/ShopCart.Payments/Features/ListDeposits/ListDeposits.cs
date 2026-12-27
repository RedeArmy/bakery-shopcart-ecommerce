using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListDeposits;

/// <summary>Los filtros ya validados. <c>From</c> es inclusivo y <c>To</c> exclusivo, en UTC.</summary>
public sealed record ListDepositsQuery(byte Status, DateTime? From, DateTime? To, string? Search, int Page, int Size);

public sealed record DepositQueueItemResponse(
    int IdPayment,
    int IdOrder,
    string OrderNumber,
    string CustomerName,
    string CustomerEmail,
    string Amount,
    int IdPaymentStatus,
    string StatusName,
    string? BankName,
    string? AccountNumber,
    string? ReferenceNumber,
    string? DepositDate,
    string? DepositedAmount,
    string? RejectionReason,
    int? IdPaymentProof,
    string? SubmittedAt,
    int? AgeHours);

/// <summary>La cola de revisión (lo más antiguo primero) y, con otro estado, su historial (lo más reciente primero).</summary>
internal sealed class ListDepositsHandler(PaymentReadsDbContext database, IClock clock)
    : IQueryHandler<ListDepositsQuery, PagedResult<DepositQueueItemResponse>>
{
    public const byte UnderReview = 2;

    public async Task<PagedResult<DepositQueueItemResponse>> HandleAsync(ListDepositsQuery query, CancellationToken cancellationToken)
    {
        var (ids, total) = query.Search is null
            ? await PageAsync(query, cancellationToken)
            : await SearchAsync(query, cancellationToken);

        // Los datos de cada pago se leen solo para las filas de la página
        var rows = await (
            from payment in database.Payments
            join order in database.Orders on payment.OrderId equals order.Id
            join buyer in database.Users on order.UserId equals buyer.Id
            join status in database.Statuses on payment.StatusId equals status.Id
            join deposit in database.Deposits on payment.Id equals deposit.PaymentId
            from account in database.BankAccounts.Where(account => account.Id == deposit.BankAccountId).DefaultIfEmpty()
            where ids.Contains(payment.Id)
            select new
            {
                payment,
                order.OrderNumber,
                buyer.FullName,
                buyer.Email,
                StatusName = status.Name,
                deposit,
                BankName = account == null ? null : account.BankName,
                AccountNumber = account == null ? null : account.AccountNumber,
                Proof = database.Proofs
                    .Where(proof => proof.PaymentId == payment.Id)
                    .OrderByDescending(proof => proof.Id)
                    .Select(proof => new { proof.Id, proof.UploadedAt })
                    .FirstOrDefault(),
            }).ToListAsync(cancellationToken);

        var now = clock.UtcNow.UtcDateTime;
        var found = rows.ToDictionary(row => row.payment.Id);
        return new PagedResult<DepositQueueItemResponse>(
            [.. ids.Where(found.ContainsKey).Select(id => found[id]).Select(row => new DepositQueueItemResponse(
                row.payment.Id,
                row.payment.OrderId,
                row.OrderNumber,
                row.FullName,
                row.Email,
                AmountText.Of(row.payment.Amount),
                row.payment.StatusId,
                row.StatusName,
                row.BankName,
                row.AccountNumber,
                row.deposit.ReferenceNumber,
                row.deposit.DepositDate is { } day ? ApiDates.Day(day) : null,
                row.deposit.DepositedAmount is { } deposited ? AmountText.Of(deposited) : null,
                row.deposit.RejectionReason,
                row.Proof?.Id,
                ApiDates.Instant(row.Proof?.UploadedAt),
                row.Proof is null ? null : HoursBetween(row.Proof.UploadedAt, now)))],
            query.Page,
            query.Size,
            // Como el procedimiento: el total viaja en las filas, así que una página vacía informa 0
            rows.Count == 0 ? 0 : total);
    }

    // Como DATEDIFF(HOUR): cuenta los cambios de hora entre los dos instantes, no las horas completas transcurridas
    private static int HoursBetween(DateTime from, DateTime to) =>
        (int)((to.Ticks / TimeSpan.TicksPerHour) - (from.Ticks / TimeSpan.TicksPerHour));

    private async Task<(List<int> Ids, int Total)> PageAsync(ListDepositsQuery query, CancellationToken cancellationToken)
    {
        var status = query.Status;
        var deposits = database.Methods.Where(method => method.Kind == "Deposit").Select(method => method.Id);
        var payments = database.Payments.Where(payment => deposits.Contains(payment.MethodId) && payment.StatusId == status);
        if (query.From is { } from)
        {
            payments = payments.Where(payment => payment.CreatedAt >= from);
        }

        if (query.To is { } to)
        {
            payments = payments.Where(payment => payment.CreatedAt < to);
        }

        var total = await payments.CountAsync(cancellationToken);
        var ordered = status == UnderReview
            ? payments.OrderBy(payment => payment.Id)
            : payments.OrderByDescending(payment => payment.Id);
        var ids = await ordered
            .Select(payment => payment.Id)
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);
        return (ids, total);
    }

    // Buscar texto obliga a mirar el pedido y el cliente de cada pago del estado; la unión por hash los lee una vez cada uno en lugar de
    // buscar el pedido de cada pago por separado, como hacía el procedimiento
    private async Task<(List<int> Ids, int Total)> SearchAsync(ListDepositsQuery query, CancellationToken cancellationToken)
    {
        var search = query.Search;
        var status = query.Status;
        var from = query.From;
        var to = query.To;
        var skip = (query.Page - 1) * (long)query.Size;
        var size = query.Size;

        var total = await database.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value
            FROM dbo.Payments AS p
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE p.IDPaymentMethod IN (SELECT IDPaymentMethod FROM dbo.PaymentMethods WHERE Kind = N'Deposit') AND p.IDPaymentStatus = {status}
              AND ({from} IS NULL OR p.CreatedAt >= {from})
              AND ({to} IS NULL OR p.CreatedAt < {to})
              AND (CHARINDEX({search}, o.OrderNumber) > 0 OR CHARINDEX({search}, u.Email) > 0 OR CHARINDEX({search}, u.FullName) > 0)
            OPTION (RECOMPILE, HASH JOIN)
            """).ToListAsync(cancellationToken);

        var ids = await database.Database.SqlQuery<int>($"""
            SELECT p.IDPayment AS Value
            FROM dbo.Payments AS p
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            WHERE p.IDPaymentMethod IN (SELECT IDPaymentMethod FROM dbo.PaymentMethods WHERE Kind = N'Deposit') AND p.IDPaymentStatus = {status}
              AND ({from} IS NULL OR p.CreatedAt >= {from})
              AND ({to} IS NULL OR p.CreatedAt < {to})
              AND (CHARINDEX({search}, o.OrderNumber) > 0 OR CHARINDEX({search}, u.Email) > 0 OR CHARINDEX({search}, u.FullName) > 0)
            ORDER BY CASE WHEN {status} = 2 THEN p.IDPayment END ASC,
                     CASE WHEN {status} <> 2 THEN p.IDPayment END DESC
            OFFSET {skip} ROWS FETCH NEXT {size} ROWS ONLY
            OPTION (RECOMPILE, HASH JOIN)
            """).ToListAsync(cancellationToken);
        return (ids, total[0]);
    }
}

internal static class ListDepositsEndpoint
{
    private const int MaxSearchLength = 100;
    private static readonly string[] Statuses = ["Pending", "UnderReview", "Approved", "Rejected"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/admin/payments/deposits", async (
                HttpContext context,
                IQueryHandler<ListDepositsQuery, PagedResult<DepositQueueItemResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var raw = context.Request.Query;
                var (page, size) = QueryReader.Paging(raw, issues);
                var status = QueryReader.Choice(raw, "status", Statuses, "UnderReview", issues);
                var search = QueryReader.Text(raw, "search", MaxSearchLength, issues);
                var from = QueryReader.Instant(raw, "from", issues);
                var to = QueryReader.Instant(raw, "to", issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                if (from is not null && to is not null && from >= to)
                {
                    return ApiResults.InvalidParameter(context, "From must be before To.");
                }

                // Los identificadores de los estados van de 1 en adelante, en el orden de la lista
                var query = new ListDepositsQuery((byte)(Array.IndexOf(Statuses, status) + 1), from, to, search, page, size);
                return Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .WithName("adminListDeposits")
            .WithTags("Payments")
            .WithSummary("Deposit review queue")
            .Produces<PagedResult<DepositQueueItemResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
