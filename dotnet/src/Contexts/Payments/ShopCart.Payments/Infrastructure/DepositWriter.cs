using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>El comprobante ya guardado en disco y lo que el cliente declara de su depósito.</summary>
internal sealed record NewProof(
    int UserId, int PaymentId, string FileName, string StorageKey, string MimeType, int SizeBytes, string Sha256,
    string ReferenceNumber, DateOnly DepositDate, decimal DepositedAmount, int? BankAccountId);

internal sealed record NewAttempt(int PaymentId, DateTime ExpiresAt);

internal sealed record LockedPayment(int OrderId, byte StatusId, byte MethodId, byte OrderStatusId, DateTime OrderedAt);

internal sealed record LockedOrder(byte StatusId, decimal Total);

/// <summary>
/// Las escrituras del cliente sobre su depósito, con las reglas y los bloqueos de <c>SP_Payments_RegisterProof</c> y
/// <c>SP_Payments_CreateDepositAttempt</c>: la aprobación, el rechazo y el vencimiento siguen en procedimientos y esperan en las mismas
/// filas. El índice <c>IX_Payments_Order</c> se fuerza para no chocar con las filas sin confirmar de otros pedidos.
/// </summary>
internal sealed class DepositWriter(PaymentsDbContext database)
{
    private const byte Pending = 1;
    private const byte UnderReview = 2;
    private const byte BankDeposit = 2;

    private static readonly AuditSubject Proofs = new("Payments", "PaymentProof");

    /// <summary>El intento de depósito abierto del pedido propio. Nulo si el pedido no es de quien pregunta.</summary>
    public async Task<Result<int>> OpenDepositAsync(int userId, int orderId, CancellationToken cancellationToken)
    {
        var own = await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Orders WHERE IDOrder = {orderId} AND IDUser = {userId}")
            .ToListAsync(cancellationToken);
        if (own.Count == 0)
        {
            return Result.Failure<int>(ProofRules.OrderNotFound);
        }

        var open = await database.Database.SqlQuery<int>($"""
            SELECT TOP (1) p.IDPayment AS Value FROM dbo.Payments AS p
            JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
            WHERE p.IDOrder = {orderId} AND p.IDPaymentStatus = {Pending} AND m.Kind = N'Deposit'
            ORDER BY p.IDPayment DESC
            """).ToListAsync(cancellationToken);
        return open.Count == 0 ? Result.Failure<int>(ProofRules.NoPendingDeposit) : Result.Success(open[0]);
    }

    public Task<Result<int>> RegisterAsync(NewProof proof, DateTime now, CancellationToken cancellationToken) =>
        InTransactionAsync(cancel => RegisterLockedAsync(proof, now, cancel), cancellationToken);

    public Task<Result<NewAttempt>> OpenAttemptAsync(int userId, int orderId, int? bankAccountId, string storedKey, DateTime now, CancellationToken cancellationToken) =>
        InTransactionAsync(cancel => AttemptLockedAsync(userId, orderId, bankAccountId, storedKey, now, cancel), cancellationToken);

    private Task<Result<T>> InTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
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

    private async Task<Result<int>> RegisterLockedAsync(NewProof proof, DateTime now, CancellationToken cancellationToken)
    {
        // Si un reintento encuentra ya registrado este archivo, la vez anterior sí llegó a confirmarse
        var registered = await database.Database.SqlQuery<int>($"SELECT IDPaymentProof AS Value FROM dbo.PaymentProofs WHERE StorageKey = {proof.StorageKey}")
            .ToListAsync(cancellationToken);
        if (registered.Count > 0)
        {
            return Result.Success(registered[0]);
        }

        // La pertenencia va en la misma consulta que bloquea el pago: el pago de otra persona responde igual que uno inexistente
        var payment = (await database.Database.SqlQuery<LockedPayment>($"""
            SELECT p.IDOrder AS OrderId, p.IDPaymentStatus AS StatusId, p.IDPaymentMethod AS MethodId, o.IDOrderStatus AS OrderStatusId, o.CreatedAt AS OrderedAt
            FROM dbo.Payments AS p WITH (UPDLOCK, ROWLOCK)
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            WHERE p.IDPayment = {proof.PaymentId} AND o.IDUser = {proof.UserId}
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        if (payment is null)
        {
            return Result.Failure<int>(ProofRules.PaymentNotFound);
        }

        // Dos subidas a la vez para el mismo pago: la segunda espera el bloqueo y lo encuentra ya en revisión
        if (payment.StatusId != Pending || payment.OrderStatusId != Pending)
        {
            return Result.Failure<int>(ProofRules.NotPending);
        }

        if (await database.UsedUpAsync(payment.OrderId, cancellationToken))
        {
            return Result.Failure<int>(ProofRules.AttemptsExceeded);
        }

        // La referencia del depósito es el número del pedido: no puede ser anterior a él, ni de un día que no ha llegado
        if (proof.DepositDate < ProofRules.LocalDay(payment.OrderedAt) || proof.DepositDate > ProofRules.LocalDay(now))
        {
            return Result.Failure<int>(ProofRules.DateOutOfRange);
        }

        // La cuenta que dice el cliente; sin ella, la que ya tenía el intento. Con cuentas activas tiene que haber una
        var stored = (await database.Database.SqlQuery<int?>($"SELECT IDBankAccount AS Value FROM dbo.PaymentDeposits WHERE IDPayment = {proof.PaymentId}")
            .ToListAsync(cancellationToken)).FirstOrDefault();
        if (proof.BankAccountId is { } chosen && chosen != stored && !await IsActiveAccountAsync(chosen, cancellationToken))
        {
            return Result.Failure<int>(ProofRules.BankAccountNotFound);
        }

        var account = proof.BankAccountId ?? stored;
        if (account is null && await ExistsAsync(
                database.Database.SqlQuery<int>($"SELECT TOP (1) 1 AS Value FROM dbo.BankAccounts WHERE IsActive = 1"), cancellationToken))
        {
            return Result.Failure<int>(ProofRules.BankAccountRequired);
        }

        // La misma boleta no puede respaldar dos pagos vigentes de la misma cuenta, ni el mismo archivo dos en revisión o aprobados.
        // Un depósito sin cuenta (anterior a pedirla) sigue bloqueando su número en todas
        if (await ExistsAsync(database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM dbo.PaymentDeposits AS d
            WHERE (d.IDBankAccount = {account} OR d.IDBankAccount IS NULL)
              AND d.ReferenceNumber = {proof.ReferenceNumber} AND d.IsCurrent = 1 AND d.IDPayment <> {proof.PaymentId}
            """), cancellationToken))
        {
            return Result.Failure<int>(ProofRules.ReferenceUsed);
        }

        if (await ExistsAsync(database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM dbo.PaymentProofs AS pr JOIN dbo.Payments AS other ON other.IDPayment = pr.IDPayment
            WHERE pr.Sha256Hash = {proof.Sha256} AND pr.IDPayment <> {proof.PaymentId} AND other.IDPaymentStatus IN (2, 3)
            """), cancellationToken))
        {
            return Result.Failure<int>(ProofRules.FileReused);
        }

        int proofId;
        try
        {
            proofId = (await database.Database.SqlQuery<int>($"""
                INSERT INTO dbo.PaymentProofs (IDPayment, OriginalFileName, StorageKey, MimeType, SizeBytes, Sha256Hash, IDUser, UploadedAt)
                VALUES ({proof.PaymentId}, {proof.FileName}, {proof.StorageKey}, {proof.MimeType}, {proof.SizeBytes}, {proof.Sha256}, {proof.UserId}, {now});
                SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
                """).ToListAsync(cancellationToken))[0];
            await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.PaymentDeposits
                SET IDBankAccount = {account}, ReferenceNumber = {proof.ReferenceNumber}, DepositDate = {proof.DepositDate.ToDateTime(TimeOnly.MinValue)}, DepositedAmount = {proof.DepositedAmount}
                WHERE IDPayment = {proof.PaymentId}
                """, cancellationToken);
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            // Dos comprobantes simultáneos con la misma boleta pasan la comprobación anterior; el índice único decide cuál gana
            return Result.Failure<int>(ProofRules.ReferenceUsed);
        }

        // El pago pasa a revisión y ya no vence: lo resuelve un operador
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Payments SET IDPaymentStatus = {UnderReview} WHERE IDPayment = {proof.PaymentId}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({proof.PaymentId}, {Pending}, {UnderReview}, {proof.UserId}, N'Customer', {now}, N'Proof registered')
            """, cancellationToken);
        database.Record(proof.UserId, Proofs, proof.PaymentId, "Create", null, new
        {
            IDPaymentProof = proofId,
            IDPayment = proof.PaymentId,
            proof.MimeType,
            proof.SizeBytes,
            Sha256Hash = proof.Sha256,
            IDBankAccount = account,
            proof.ReferenceNumber,
            DepositedAmount = proof.DepositedAmount.ToString("0.00", CultureInfo.InvariantCulture),
        });
        await database.EnqueueAsync(OutboxKinds.ProofUploaded, payment.OrderId, cancellationToken);
        return Result.Success(proofId);
    }

    private async Task<Result<NewAttempt>> AttemptLockedAsync(
        int userId, int orderId, int? bankAccountId, string storedKey, DateTime now, CancellationToken cancellationToken)
    {
        var order = (await database.Database.SqlQuery<LockedOrder>($"""
            SELECT IDOrderStatus AS StatusId, Total FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {orderId} AND IDUser = {userId}
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        if (order is null)
        {
            return Result.Failure<NewAttempt>(ProofRules.OrderNotFound);
        }

        if (order.StatusId != Pending)
        {
            return Result.Failure<NewAttempt>(ProofRules.NotAwaitingPayment);
        }

        // Un solo intento abierto por pedido
        if (await ExistsAsync(database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM dbo.Payments WITH (INDEX(IX_Payments_Order)) WHERE IDOrder = {orderId} AND IDPaymentStatus IN (1, 2)
            """), cancellationToken))
        {
            return Result.Failure<NewAttempt>(ProofRules.AttemptOpen);
        }

        if (await database.UsedUpAsync(orderId, cancellationToken))
        {
            return Result.Failure<NewAttempt>(ProofRules.AttemptsExceeded);
        }

        // Sin cuenta indicada se repite la del intento anterior si sigue activa; si no, se elige al subir el comprobante
        if (bankAccountId is { } asked && !await IsActiveAccountAsync(asked, cancellationToken))
        {
            return Result.Failure<NewAttempt>(ProofRules.BankAccountNotFound);
        }

        bankAccountId ??= (await database.Database.SqlQuery<int?>($"""
            SELECT TOP (1) d.IDBankAccount AS Value FROM dbo.PaymentDeposits AS d
            JOIN dbo.Payments AS p ON p.IDPayment = d.IDPayment
            WHERE p.IDOrder = {orderId} ORDER BY p.IDPayment DESC
            """).ToListAsync(cancellationToken)).FirstOrDefault();
        if (bankAccountId is { } inherited && !await IsActiveAccountAsync(inherited, cancellationToken))
        {
            bankAccountId = null;
        }

        // El nuevo intento conserva el método de depósito del anterior; el original solo si el pedido nunca tuvo uno
        var method = (await database.Database.SqlQuery<byte?>($"""
            SELECT TOP (1) p.IDPaymentMethod AS Value FROM dbo.Payments AS p WITH (INDEX(IX_Payments_Order))
            JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
            WHERE p.IDOrder = {orderId} AND m.Kind = N'Deposit'
            ORDER BY p.IDPayment DESC
            """).ToListAsync(cancellationToken)).FirstOrDefault() ?? BankDeposit;

        // El intento vive lo que le quede a la reserva, que el rechazo ya amplió
        var reservation = (await database.Database.SqlQuery<DateTime>($"""
            SELECT ExpiresAt AS Value FROM dbo.Reservations WHERE IDOrder = {orderId} AND Status = N'Active'
            """).ToListAsync(cancellationToken)).FirstOrDefault();
        if (reservation <= now)
        {
            return Result.Failure<NewAttempt>(ProofRules.ReservationExpired);
        }

        int paymentId;
        try
        {
            paymentId = (await database.Database.SqlQuery<int>($"""
                INSERT INTO dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
                VALUES ({orderId}, {method}, {Pending}, {order.Total}, {storedKey}, {reservation}, {now});
                SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
                """).ToListAsync(cancellationToken))[0];
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            return Result.Failure<NewAttempt>(ProofRules.KeyInUse);
        }

        await database.Database.ExecuteSqlAsync($"INSERT INTO dbo.PaymentDeposits (IDPayment, IDBankAccount) VALUES ({paymentId}, {bankAccountId})", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({paymentId}, NULL, {Pending}, {userId}, N'Customer', {now}, N'New deposit attempt')
            """, cancellationToken);
        return Result.Success(new NewAttempt(paymentId, reservation));
    }

    private Task<bool> IsActiveAccountAsync(int id, CancellationToken cancellationToken) => ExistsAsync(
        database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.BankAccounts WHERE IDBankAccount = {id} AND IsActive = 1"),
        cancellationToken);

    private static async Task<bool> ExistsAsync(IQueryable<int> query, CancellationToken cancellationToken) =>
        (await query.ToListAsync(cancellationToken)).Count > 0;
}
