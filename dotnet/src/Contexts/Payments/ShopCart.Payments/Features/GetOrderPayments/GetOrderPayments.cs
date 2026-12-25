using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Payments.Features.GetOrderPayments;

public sealed record GetOrderPaymentsQuery(int Actor, bool AsStaff, int Order);

public sealed record PaymentProofResponse(int IdPaymentProof, string OriginalFileName, string MimeType, int SizeBytes, string UploadedAt);

/// <summary>Un intento de pago tal como lo publica el contrato (<c>Payment</c> en openapi.yaml).</summary>
public sealed record OrderPaymentResponse(
    int IdPayment,
    int IdPaymentMethod,
    string MethodCode,
    string MethodKind,
    int IdPaymentStatus,
    string StatusName,
    string Amount,
    string ExpiresAt,
    string CreatedAt,
    string? ResolvedAt,
    int? IdBankAccount,
    string? BankName,
    string? AccountType,
    string? AccountNumber,
    string? HolderName,
    string? Instructions,
    string? ReferenceNumber,
    string? DepositDate,
    string? DepositedAmount,
    bool? IsCurrent,
    string? RejectionReason,
    string? ReviewedAt,
    int AttemptsRejected,
    int MaxAttempts,
    IReadOnlyList<PaymentProofResponse> Proofs);

/// <summary>Los intentos de pago de un pedido, el más reciente primero. Nulo si el pedido no existe o no es de quien pregunta.</summary>
internal sealed class GetOrderPaymentsHandler(PaymentReadsDbContext database)
    : IQueryHandler<GetOrderPaymentsQuery, IReadOnlyList<OrderPaymentResponse>?>
{
    private const byte Rejected = 4;
    private const int DefaultAttempts = 3;

    public async Task<IReadOnlyList<OrderPaymentResponse>?> HandleAsync(GetOrderPaymentsQuery query, CancellationToken cancellationToken)
    {
        var visible = await database.Orders.AnyAsync(
            order => order.Id == query.Order && (query.AsStaff || order.UserId == query.Actor), cancellationToken);
        if (!visible)
        {
            return null;
        }

        var rows = await (
            from payment in database.Payments
            join method in database.Methods on payment.MethodId equals method.Id
            join status in database.Statuses on payment.StatusId equals status.Id
            from deposit in database.Deposits.Where(deposit => deposit.PaymentId == payment.Id).DefaultIfEmpty()
            from account in database.BankAccounts.Where(account => account.Id == deposit.BankAccountId).DefaultIfEmpty()
            where payment.OrderId == query.Order
            orderby payment.Id descending
            select new { payment, method, StatusName = status.Name, deposit, account }).ToListAsync(cancellationToken);

        var payments = rows.Select(row => row.payment.Id).ToList();
        var proofs = (await database.Proofs
                .Where(proof => payments.Contains(proof.PaymentId))
                .OrderBy(proof => proof.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(proof => proof.PaymentId);

        var setting = await database.Settings
            .Where(row => row.Key == "MaxDepositAttempts")
            .Select(row => row.Value)
            .FirstOrDefaultAsync(cancellationToken);
        var maxAttempts = int.TryParse(setting, NumberStyles.Integer, CultureInfo.InvariantCulture, out var configured) ? configured : DefaultAttempts;
        var rejected = rows.Count(row => row.payment.StatusId == Rejected);

        return [.. rows.Select(row => new OrderPaymentResponse(
            row.payment.Id,
            row.payment.MethodId,
            row.method.Code,
            row.method.Kind,
            row.payment.StatusId,
            row.StatusName,
            AmountText.Of(row.payment.Amount),
            ApiDates.Instant(row.payment.ExpiresAt),
            ApiDates.Instant(row.payment.CreatedAt),
            ApiDates.Instant(row.payment.ResolvedAt),
            row.deposit?.BankAccountId,
            row.account?.BankName,
            row.account?.AccountType,
            row.account?.AccountNumber,
            row.account?.HolderName,
            row.account?.Instructions,
            row.deposit?.ReferenceNumber,
            row.deposit?.DepositDate is { } day ? ApiDates.Day(day) : null,
            row.deposit?.DepositedAmount is { } deposited ? AmountText.Of(deposited) : null,
            row.deposit?.IsCurrent,
            row.deposit?.RejectionReason,
            ApiDates.Instant(row.deposit?.ReviewedAt),
            rejected,
            maxAttempts,
            [.. proofs[row.payment.Id].Select(proof => new PaymentProofResponse(
                proof.Id, proof.OriginalFileName, proof.MimeType, proof.SizeBytes, ApiDates.Instant(proof.UploadedAt)))]))];
    }
}

internal static class GetOrderPaymentsEndpoint
{
    public static void Map(RouteGroupBuilder group)
    {
        Map(group, "/orders/{id}/payment", asStaff: false, "getOrderPayments", "Payment attempts of an own order", AccessRoles.Customer);
        Map(group, "/admin/orders/{id}/payment", asStaff: true, "adminGetOrderPayments", "Payment attempts of any order", AccessRoles.Operator, AccessRoles.Administrator);
    }

    private static void Map(RouteGroupBuilder group, string path, bool asStaff, string name, string summary, params string[] roles) =>
        group.MapGet(path, async (
                HttpContext context,
                string id,
                IQueryHandler<GetOrderPaymentsQuery, IReadOnlyList<OrderPaymentResponse>?> handler,
                CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var order) is { } failure)
                {
                    return failure;
                }

                var found = await handler.HandleAsync(new GetOrderPaymentsQuery(context.ActorId(), asStaff, order), cancellationToken);
                return found is null ? ApiResults.NotFound(context, "Order not found.") : Results.Ok(found);
            })
            .RequireRoles(roles)
            .WithName(name)
            .WithTags("Payments")
            .WithSummary(summary)
            .Produces<IReadOnlyList<OrderPaymentResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
