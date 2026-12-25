using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.ListRefunds;

public sealed record ListRefundsQuery(string? Status, int Limit);

/// <summary><c>Amount</c> viaja también como número porque así lo publicaba el procedimiento; el que se muestra es <c>AmountText</c>.</summary>
public sealed record RefundResponse(
    int IdRefund,
    int IdPayment,
    int IdOrder,
    string OrderNumber,
    int? IdReturn,
    decimal Amount,
    string AmountText,
    string Reason,
    string Status,
    string? ExternalReference,
    string CreatedAt,
    string? ProcessedAt);

/// <summary>Los reembolsos, los más antiguos primero: uno pendiente debe atenderse en orden.</summary>
internal sealed class ListRefundsHandler(PaymentReadsDbContext database) : IQueryHandler<ListRefundsQuery, IReadOnlyList<RefundResponse>>
{
    public async Task<IReadOnlyList<RefundResponse>> HandleAsync(ListRefundsQuery query, CancellationToken cancellationToken)
    {
        var refunds = database.Refunds.AsQueryable();
        if (query.Status is { } status)
        {
            refunds = refunds.Where(refund => refund.Status == status);
        }

        var rows = await (
            from refund in refunds
            join payment in database.Payments on refund.PaymentId equals payment.Id
            join order in database.Orders on payment.OrderId equals order.Id
            orderby refund.CreatedAt, refund.Id
            select new { refund, payment.OrderId, order.OrderNumber })
            .Take(query.Limit)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(row => new RefundResponse(
            row.refund.Id,
            row.refund.PaymentId,
            row.OrderId,
            row.OrderNumber,
            row.refund.ReturnId,
            row.refund.Amount,
            Features.AmountText.Of(row.refund.Amount),
            row.refund.Reason,
            row.refund.Status,
            row.refund.ExternalReference,
            ApiDates.Instant(row.refund.CreatedAt),
            ApiDates.Instant(row.refund.ProcessedAt)))];
    }
}

internal static class ListRefundsEndpoint
{
    private const int DefaultLimit = 100;
    private const int MaxLimit = 500;
    private static readonly string[] Statuses = ["Pending", "Processed", "Failed"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/admin/refunds", async (
                HttpContext context,
                IQueryHandler<ListRefundsQuery, IReadOnlyList<RefundResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var raw = context.Request.Query;
                var status = raw.ContainsKey("status") ? QueryReader.Choice(raw, "status", Statuses, Statuses[0], issues) : null;
                var limit = QueryReader.Whole(raw, "limit", DefaultLimit, 1, MaxLimit, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                return Results.Ok(await handler.HandleAsync(new ListRefundsQuery(status, limit), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListRefunds")
            .WithTags("Payments")
            .WithSummary("Refunds")
            .Produces<IReadOnlyList<RefundResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
