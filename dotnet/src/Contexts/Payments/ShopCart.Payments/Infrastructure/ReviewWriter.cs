using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

internal sealed record ReviewedPayment(int OrderId, byte StatusId, decimal Amount, string Kind);

internal sealed record PayingOrder(byte StatusId, string OrderNumber, int CustomerId);

/// <summary>Quién confirma un pago: una persona del personal o el aviso de un proveedor, que no tiene usuario.</summary>
internal sealed record Confirmation(int? Actor, string Source, decimal? ProviderFee = null)
{
    public static Confirmation By(int actor) => new(actor, "Operator");
}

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
            return await ConfirmAsync(Confirmation.By(actor), paymentId, payment, now, cancel);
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
                ? await ConfirmAsync(Confirmation.By(actor), paymentId, payment, now, cancel)
                : Result.Failure<string>(ReviewRules.CashNotPending);
        }, cancellationToken);

    /// <summary>
    /// El cobro que avisa el proveedor, con las reglas de <c>SP_Payments_ConfirmPayment</c>, dentro de la transacción del aviso. El
    /// dinero que llega cuando el pedido ya no lo puede recibir no lo resucita: queda un reembolso pendiente.
    /// </summary>
    /// <remarks>
    /// Un importe distinto del pago nunca lo aprueba: queda un reembolso pendiente por lo recibido y el pedido vence solo. Ese
    /// reembolso, en cualquier estado, sigue impidiendo aprobarlo, porque otra vía puede informar el importe esperado.
    /// </remarks>
    public async Task<string> ConfirmCardAsync(int paymentId, decimal? received, Confirmation by, DateTime now, CancellationToken cancellationToken)
    {
        var payment = (await LockAsync(paymentId, cancellationToken))!;
        if (payment.StatusId == Approved)
        {
            await CompleteFeeAsync(paymentId, payment.OrderId, by, now, cancellationToken);
            // Ya aprobado: el dinero no se toca, pero la diferencia se avisa
            return received == payment.Amount ? ReviewRules.AlreadyApproved : ReviewRules.AmountMismatch;
        }

        // Otra moneda no se puede anotar como un reembolso en quetzales: solo se avisa
        if (received is null || await HasMismatchRefundAsync(paymentId, cancellationToken))
        {
            return ReviewRules.AmountMismatch;
        }

        var orderPending = (await database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM dbo.Orders AS o
            WHERE o.IDOrder = {payment.OrderId} AND o.IDOrderStatus = {OrderPending}
              AND EXISTS (SELECT 1 FROM dbo.Reservations AS r WHERE r.IDOrder = o.IDOrder AND r.Status = N'Active')
            """).ToListAsync(cancellationToken)).Count > 0;
        if (payment.StatusId != Pending || !orderPending)
        {
            await OpenRefundAsync(paymentId, received.Value, "Payment received after the order was cancelled or expired", now, cancellationToken);
            return ReviewRules.Orphan;
        }

        if (received != payment.Amount)
        {
            await OpenRefundAsync(paymentId, received.Value, ReviewRules.MismatchRefundReason, now, cancellationToken);
            return ReviewRules.AmountMismatch;
        }

        var confirmed = await ConfirmAsync(by, paymentId, payment, now, cancellationToken);
        return confirmed.IsSuccess ? confirmed.Value : throw new InvalidOperationException(confirmed.Error.Message);
    }

    private async Task<bool> HasMismatchRefundAsync(int paymentId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>(
                $"SELECT 1 AS Value FROM dbo.Refunds WHERE IDPayment = {paymentId} AND Reason = {ReviewRules.MismatchRefundReason}")
            .ToListAsync(cancellationToken)).Count > 0;

    // Uno por pago mientras no haya fallado
    private Task<int> OpenRefundAsync(int paymentId, decimal amount, string reason, DateTime now, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlAsync($"""
            IF NOT EXISTS (SELECT 1 FROM dbo.Refunds WHERE IDPayment = {paymentId} AND IDReturn IS NULL AND Status <> N'Failed')
              INSERT INTO dbo.Refunds (IDPayment, IDReturn, Amount, Reason, Status, CreatedAt)
              VALUES ({paymentId}, NULL, {amount}, {reason}, N'Pending', {now})
            """, cancellationToken);

    // La verificación y la conciliación no saben la comisión; el webhook que llega después la completa, una sola vez
    private async Task CompleteFeeAsync(int paymentId, int orderId, Confirmation by, DateTime now, CancellationToken cancellationToken)
    {
        if (by.ProviderFee is not { } fee)
        {
            return;
        }

        var completed = await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.Payments SET ProviderFee = {fee} WHERE IDPayment = {paymentId} AND ProviderFee IS NULL", cancellationToken);
        if (completed == 1)
        {
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt)
                VALUES ({orderId}, {paymentId}, N'Fee', {-fee}, {by.Actor}, {now})
                """, cancellationToken);
        }
    }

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
    private async Task<Result<string>> ConfirmAsync(Confirmation by, int paymentId, ReviewedPayment payment, DateTime now, CancellationToken cancellationToken)
    {
        var order = (await database.Database.SqlQuery<PayingOrder>($"""
            SELECT IDOrderStatus AS StatusId, OrderNumber, IDUser AS CustomerId FROM dbo.Orders WHERE IDOrder = {payment.OrderId}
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
        if (by.ProviderFee is not null)
        {
            await database.Database.ExecuteSqlAsync($"UPDATE dbo.Payments SET ProviderFee = {by.ProviderFee} WHERE IDPayment = {paymentId}", cancellationToken);
        }

        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Orders SET IDOrderStatus = {OrderPaid}, PaidAt = {now} WHERE IDOrder = {payment.OrderId}", cancellationToken);
        // El movimiento necesita un usuario; cuando confirma el sistema se atribuye al cliente del pedido
        await TakeOutOfStockAsync(by.Actor ?? order.CustomerId, payment.OrderId, order.OrderNumber, now, cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Reservations SET Status = N'Consumed' WHERE IDReservation = {reservation}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt)
            VALUES ({payment.OrderId}, {paymentId}, N'Charge', {payment.Amount}, {by.Actor}, {now})
            """, cancellationToken);
        if (by.ProviderFee is { } charged)
        {
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt)
                VALUES ({payment.OrderId}, {paymentId}, N'Fee', {-charged}, {by.Actor}, {now})
                """, cancellationToken);
        }

        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({paymentId}, {payment.StatusId}, {Approved}, {by.Actor}, {by.Source}, {now}, N'Payment approved')
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt, Comment)
            VALUES ({payment.OrderId}, {OrderPending}, {OrderPaid}, {by.Actor}, {now}, N'Payment approved')
            """, cancellationToken);
        database.Record(by.Actor, Payments, paymentId, "StatusChange", new { IDPaymentStatus = payment.StatusId }, new { IDPaymentStatus = Approved });
        await database.EnqueueAsync(OutboxKinds.PaymentApproved, payment.OrderId, cancellationToken);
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
        await database.EnqueueAsync(OutboxKinds.PaymentRejected, orderId, cancellationToken);

        if (await database.UsedUpAsync(orderId, cancellationToken))
        {
            // Cancelar libera lo que el pedido retenía
            await database.CancelPendingOrderAsync(
                new PendingCancellation(orderId, Cancelled, "Maximum deposit attempts reached", "Operator", actor, now), cancellationToken);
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
