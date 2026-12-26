using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Cierra un reembolso: procesado es lo que escribe el libro de dinero.</summary>
internal sealed class RefundWriter(PaymentsDbContext database)
{
    private const byte Approved = 3;
    private const byte Refunded = 7;

    private static readonly AuditSubject Subject = new("Payments", "Refund");

    private sealed record Refund(int PaymentId, decimal Amount, string Status);

    private sealed record RefundedPayment(int OrderId, byte StatusId, decimal Amount);

    public Task<Result<int>> MarkAsync(
        int actor, int refundId, string status, string? reference, DateTime now, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, RefundRules.NotAdministrator, async cancel =>
        {
            var paymentId = (await database.Database.SqlQuery<int>($"SELECT IDPayment AS Value FROM dbo.Refunds WHERE IDRefund = {refundId}")
                .ToListAsync(cancel)).Cast<int?>().FirstOrDefault();
            if (paymentId is null)
            {
                return Result.Failure<int>(RefundRules.NotFound);
            }

            // Primero el pago y después el reembolso: el mismo orden con el que un cobro tardío abre uno, para no esperarse en círculo
            var payment = (await database.Database.SqlQuery<RefundedPayment>($"""
                SELECT IDOrder AS OrderId, IDPaymentStatus AS StatusId, Amount
                FROM dbo.Payments WITH (UPDLOCK, ROWLOCK, INDEX(PK_Payments)) WHERE IDPayment = {paymentId}
                """).ToListAsync(cancel))[0];
            var refund = (await database.Database.SqlQuery<Refund>($"""
                SELECT IDPayment AS PaymentId, Amount, Status
                FROM dbo.Refunds WITH (UPDLOCK, ROWLOCK, INDEX(PK_Refunds)) WHERE IDRefund = {refundId}
                """).ToListAsync(cancel))[0];

            // El mismo resultado dos veces: el segundo administrador no duplica el asiento del libro
            if (refund.Status == status)
            {
                return Result.Success(refundId);
            }

            if (refund.Status == RefundRules.Processed)
            {
                return Result.Failure<int>(RefundRules.AlreadyProcessed);
            }

            var kept = status == RefundRules.Processed ? reference : null;
            await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.Refunds SET Status = {status}, ExternalReference = ISNULL({kept}, ExternalReference), ProcessedAt = {now}
                WHERE IDRefund = {refundId}
                """, cancel);
            if (status == RefundRules.Processed)
            {
                await WriteLedgerAsync(actor, refundId, refund, payment, now, cancel);
            }

            // Como lo escribía FOR JSON: sin referencia, la clave no aparece
            object current = reference is null ? new { Status = status } : new { Status = status, ExternalReference = reference };
            database.Record(actor, Subject, refundId, "StatusChange", new { refund.Status }, current);
            return Result.Success(refundId);
        }, cancellationToken);

    private async Task WriteLedgerAsync(
        int actor, int refundId, Refund refund, RefundedPayment payment, DateTime now, CancellationToken cancellationToken)
    {
        // Un pago tardío nunca se aprobó, así que su cobro no está en el libro: se anota para que el reembolso tenga contra qué restar
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt)
            SELECT {payment.OrderId}, {refund.PaymentId}, N'Charge', {refund.Amount}, {actor}, {now}
            WHERE NOT EXISTS (SELECT 1 FROM dbo.FinancialMovements WHERE IDPayment = {refund.PaymentId} AND Type = N'Charge')
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, IDRefund, Type, Amount, IDUser, CreatedAt)
            VALUES ({payment.OrderId}, {refund.PaymentId}, {refundId}, N'Refund', {-refund.Amount}, {actor}, {now})
            """, cancellationToken);

        // Cuando lo devuelto iguala lo cobrado el pago pasa a Refunded; las devoluciones parciales lo dejan aprobado
        if (payment.StatusId != Approved)
        {
            return;
        }

        var returned = (await database.Database.SqlQuery<decimal>(
                $"SELECT SUM(Amount) AS Value FROM dbo.Refunds WHERE IDPayment = {refund.PaymentId} AND Status = N'Processed'")
            .ToListAsync(cancellationToken))[0];
        if (returned >= payment.Amount)
        {
            await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.Payments SET IDPaymentStatus = {Refunded} WHERE IDPayment = {refund.PaymentId}", cancellationToken);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
                VALUES ({refund.PaymentId}, {Approved}, {Refunded}, {actor}, N'Operator', {now}, N'Refunded in full')
                """, cancellationToken);
        }
    }
}
