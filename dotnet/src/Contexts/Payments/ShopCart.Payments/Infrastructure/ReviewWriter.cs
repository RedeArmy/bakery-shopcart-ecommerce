using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

internal sealed record ReviewedPayment(int OrderId, byte StatusId, decimal Amount, string Kind);

internal sealed record PayingOrder(byte StatusId, string OrderNumber);

internal sealed record SoldUnits(int HolderId, int Units);

/// <summary>
/// Lo que hace el personal con un pago, con las reglas y el orden de bloqueos de <c>SP_Payments_ApproveDeposit</c>,
/// <c>SP_Payments_RejectDeposit</c>, <c>SP_Payments_ConfirmCash</c> y <c>SP_Payments_ConfirmPayment</c>. El orden de los bloqueos no es
/// el suyo: primero el pedido, como la cancelación y la devolución, después el pago por su clave primaria y al final las existencias en
/// orden ascendente.
/// </summary>
internal sealed class ReviewWriter(PaymentsDbContext database)
{
    private const byte Pending = 1;
    private const byte UnderReview = 2;
    private const byte Approved = 3;
    private const byte Rejected = 4;
    private const byte Cancelled = 8;
    private const byte OrderPending = 1;
    private const byte OrderPaid = 2;
    private const byte SaleMovement = 2;
    private const int DefaultGraceHours = 12;

    private static readonly AuditSubject Payments = new("Payments", "Payment");

    public Task<Result<string>> ApproveDepositAsync(int actor, int paymentId, DateTime now, CancellationToken cancellationToken) =>
        InTransactionAsync(async cancel =>
        {
            if (!await IsActiveStaffAsync(actor, cancel))
            {
                return Result.Failure<string>(ReviewRules.ReviewerNotAllowed);
            }

            var payment = await LockAsync(paymentId, cancel);
            if (payment is not { Kind: "Deposit" })
            {
                return Result.Failure<string>(ProofRules.PaymentNotFound);
            }

            // Dos operadores aprobando a la vez: el segundo recibe el no-op idempotente
            if (payment.StatusId == Approved)
            {
                return Result.Success(ReviewRules.AlreadyApproved);
            }

            if (payment.StatusId != UnderReview)
            {
                return Result.Failure<string>(payment.StatusId == Rejected ? ReviewRules.AlreadyWasRejected : ReviewRules.NoProofUnderReview);
            }

            var deposited = (await database.Database.SqlQuery<decimal?>($"SELECT DepositedAmount AS Value FROM dbo.PaymentDeposits WHERE IDPayment = {paymentId}")
                .ToListAsync(cancel)).FirstOrDefault();

            // Aprobar un monto distinto sería una aprobación parcial: se rechaza con el motivo, para que el cliente sepa qué corregir
            if (deposited != payment.Amount)
            {
                await RejectLockedAsync(actor, paymentId, payment.OrderId, ReviewRules.AmountMismatchReason, now, cancel);
                return Result.Success(ReviewRules.RejectedAmountMismatch);
            }

            await database.Database.ExecuteSqlAsync($"UPDATE dbo.PaymentDeposits SET IDReviewerUser = {actor}, ReviewedAt = {now} WHERE IDPayment = {paymentId}", cancel);
            return await ConfirmAsync(actor, paymentId, payment, now, cancel);
        }, cancellationToken);

    public Task<Result<string>> RejectDepositAsync(int actor, int paymentId, string reason, DateTime now, CancellationToken cancellationToken) =>
        InTransactionAsync(async cancel =>
        {
            if (!await IsActiveStaffAsync(actor, cancel))
            {
                return Result.Failure<string>(ReviewRules.ReviewerNotAllowed);
            }

            var payment = await LockAsync(paymentId, cancel);
            if (payment is not { Kind: "Deposit" })
            {
                return Result.Failure<string>(ProofRules.PaymentNotFound);
            }

            if (payment.StatusId == Rejected)
            {
                return Result.Success(ReviewRules.AlreadyRejected);
            }

            return payment.StatusId == UnderReview
                ? Result.Success(await RejectLockedAsync(actor, paymentId, payment.OrderId, reason, now, cancel))
                : Result.Failure<string>(ReviewRules.NotUnderReview);
        }, cancellationToken);

    public Task<Result<string>> ConfirmCashAsync(int actor, int paymentId, DateTime now, CancellationToken cancellationToken) =>
        InTransactionAsync(async cancel =>
        {
            if (!await IsActiveStaffAsync(actor, cancel))
            {
                return Result.Failure<string>(ReviewRules.CollectorNotAllowed);
            }

            var payment = await LockAsync(paymentId, cancel);
            if (payment is not { Kind: "Cash" })
            {
                return Result.Failure<string>(ProofRules.PaymentNotFound);
            }

            if (payment.StatusId == Approved)
            {
                return Result.Success(ReviewRules.AlreadyApproved);
            }

            return payment.StatusId == Pending
                ? await ConfirmAsync(actor, paymentId, payment, now, cancel)
                : Result.Failure<string>(ReviewRules.CashNotPending);
        }, cancellationToken);

    private Task<Result<string>> InTransactionAsync(Func<CancellationToken, Task<Result<string>>> change, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var result = await change(cancel);
            if (result.IsSuccess)
            {
                await database.SaveChangesAsync(cancel);
                await transaction.CommitAsync(cancel);
            }

            return result;
        }, cancellationToken);

    // El token puede ser anterior a que se desactivara la cuenta: se comprueba en la base
    private async Task<bool> IsActiveStaffAsync(int actor, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Users WHERE IDUser = {actor} AND IDRole IN (2, 3) AND IsActive = 1")
            .ToListAsync(cancellationToken)).Count > 0;

    // Primero el pedido y después el pago: cancelar toma ese orden, y con el contrario las dos operaciones se esperaban en círculo. El
    // pedido de un pago no cambia, así que se puede averiguar antes sin bloquear. El pago entra siempre por su clave primaria: con otro
    // camino de acceso aprobar y rechazar también se esperaban
    private async Task<ReviewedPayment?> LockAsync(int paymentId, CancellationToken cancellationToken)
    {
        var order = (await database.Database.SqlQuery<int>($"SELECT IDOrder AS Value FROM dbo.Payments WHERE IDPayment = {paymentId}")
            .ToListAsync(cancellationToken)).Cast<int?>().FirstOrDefault();
        if (order is null)
        {
            return null;
        }

        await database.Database.SqlQuery<int>($"SELECT IDOrder AS Value FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {order}")
            .ToListAsync(cancellationToken);
        return (await database.Database.SqlQuery<ReviewedPayment>($"""
            SELECT p.IDOrder AS OrderId, p.IDPaymentStatus AS StatusId, p.Amount, m.Kind
            FROM dbo.Payments AS p WITH (UPDLOCK, ROWLOCK, INDEX(PK_Payments))
            JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
            WHERE p.IDPayment = {paymentId}
            """).ToListAsync(cancellationToken)).SingleOrDefault();
    }

    /// <summary>Aprueba el pago bloqueado: pedido pagado, salida del inventario, cobro en el libro e historiales.</summary>
    private async Task<Result<string>> ConfirmAsync(int actor, int paymentId, ReviewedPayment payment, DateTime now, CancellationToken cancellationToken)
    {
        var order = (await database.Database.SqlQuery<PayingOrder>($"""
            SELECT IDOrderStatus AS StatusId, OrderNumber FROM dbo.Orders WHERE IDOrder = {payment.OrderId}
            """).ToListAsync(cancellationToken))[0];

        if (order.StatusId != OrderPending)
        {
            return Result.Failure<string>(ReviewRules.OrderNotPending);
        }

        // Sin reserva viva sus unidades ya volvieron al stock: descontarlas otra vez lo descuadraría
        var reservation = (await database.Database.SqlQuery<int>($"SELECT IDReservation AS Value FROM dbo.Reservations WHERE IDOrder = {payment.OrderId} AND Status = N'Active'")
            .ToListAsync(cancellationToken)).Cast<int?>().FirstOrDefault();
        if (reservation is null)
        {
            return Result.Failure<string>(ReviewRules.ReservationNotActive);
        }

        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Payments SET IDPaymentStatus = {Approved}, ResolvedAt = {now} WHERE IDPayment = {paymentId}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Orders SET IDOrderStatus = {OrderPaid}, PaidAt = {now} WHERE IDOrder = {payment.OrderId}", cancellationToken);
        await TakeOutOfStockAsync(actor, payment.OrderId, order.OrderNumber, now, cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Reservations SET Status = N'Consumed' WHERE IDReservation = {reservation}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt)
            VALUES ({payment.OrderId}, {paymentId}, N'Charge', {payment.Amount}, {actor}, {now})
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({paymentId}, {payment.StatusId}, {Approved}, {actor}, N'Operator', {now}, N'Payment approved')
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt, Comment)
            VALUES ({payment.OrderId}, {OrderPending}, {OrderPaid}, {actor}, {now}, N'Payment approved')
            """, cancellationToken);
        database.Record(actor, Payments, paymentId, "StatusChange", new { IDPaymentStatus = payment.StatusId }, new { IDPaymentStatus = Approved });
        return Result.Success(ReviewRules.Approved);
    }

    // Las variantes en orden ascendente, el mismo de la reserva y de la cancelación
    private async Task TakeOutOfStockAsync(int actor, int orderId, string orderNumber, DateTime now, CancellationToken cancellationToken)
    {
        var sold = await database.Database.SqlQuery<SoldUnits>($"""
            SELECT v.IDStockHolder AS HolderId, SUM(l.Quantity * v.UnitsPerPack) AS Units
            FROM dbo.OrderLines AS l WITH (INDEX(IX_OrderLines_Order)) JOIN dbo.Variants AS v ON v.IDVariant = l.IDVariant
            WHERE l.IDOrder = {orderId} GROUP BY v.IDStockHolder
            """).ToListAsync(cancellationToken);
        var reason = $"Sale of order {orderNumber}";
        foreach (var units in sold.OrderBy(item => item.HolderId))
        {
            var onHand = (await database.Database.SqlQuery<int>(
                    $"SELECT OnHandStock AS Value FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {units.HolderId}")
                .ToListAsync(cancellationToken))[0];
            var balance = onHand - units.Units;
            await database.Database.ExecuteSqlAsync(
                $"UPDATE dbo.Variants SET OnHandStock = {balance}, ReservedStock = ReservedStock - {units.Units} WHERE IDVariant = {units.HolderId}", cancellationToken);
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser, IDOrder, CreatedAt)
                VALUES ({units.HolderId}, {SaleMovement}, {-units.Units}, {balance}, {reason}, {actor}, {orderId}, {now})
                """, cancellationToken);
        }
    }

    /// <summary>Rechaza el depósito bloqueado. Sin más intentos el pedido se cancela; con ellos, la reserva se amplía.</summary>
    private async Task<string> RejectLockedAsync(int actor, int paymentId, int orderId, string reason, DateTime now, CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Payments SET IDPaymentStatus = {Rejected}, ResolvedAt = {now} WHERE IDPayment = {paymentId}", cancellationToken);

        // IsCurrent = 0 libera la boleta para que el cliente pueda corregirla en otro intento
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.PaymentDeposits SET IsCurrent = 0, RejectionReason = {reason}, IDReviewerUser = {actor}, ReviewedAt = {now}
            WHERE IDPayment = {paymentId}
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({paymentId}, {UnderReview}, {Rejected}, {actor}, N'Operator', {now}, {reason})
            """, cancellationToken);
        database.Record(actor, Payments, paymentId, "StatusChange", new { IDPaymentStatus = UnderReview }, new { IDPaymentStatus = Rejected });

        if (await database.UsedUpAsync(orderId, cancellationToken))
        {
            // Cancelar libera lo que el pedido retenía; el procedimiento lo comparten el vencimiento y la cancelación
            await database.Database.ExecuteSqlAsync($"""
                EXEC dbo.SP_Orders_CancelPending @IDOrder = {orderId}, @OpenPaymentStatus = {Cancelled}, @Reason = N'Maximum deposit attempts reached',
                     @Source = N'Operator', @IDUser = {actor}, @Now = {now}
                """, cancellationToken);
            return ReviewRules.RejectedOrderCancelled;
        }

        var grace = now.AddHours(await database.SettingAsync("RejectionGraceHours", DefaultGraceHours, cancellationToken));
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Reservations SET ExpiresAt = CASE WHEN ExpiresAt > {grace} THEN ExpiresAt ELSE {grace} END
            WHERE IDOrder = {orderId} AND Status = N'Active'
            """, cancellationToken);
        return ReviewRules.Rejected;
    }
}
