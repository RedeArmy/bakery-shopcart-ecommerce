using Microsoft.EntityFrameworkCore;

namespace ShopCart.PersistenceKernel;

/// <summary>Qué pasó. El texto del aviso se compone al enviarlo, con los datos de ese momento.</summary>
public static class OutboxKinds
{
    public const string OrderPlaced = "OrderPlaced";
    public const string OrderStatusChanged = "OrderStatusChanged";
    public const string OrderCancelled = "OrderCancelled";
    public const string PaymentApproved = "PaymentApproved";
    public const string PaymentRejected = "PaymentRejected";
    public const string ProofUploaded = "ProofUploaded";
    public const string BankAccountChanged = "BankAccountChanged";
    public const string PasswordResetRequested = "PasswordResetRequested";
    public const string EmailVerificationRequested = "EmailVerificationRequested";
    public const string PasswordChanged = "PasswordChanged";
}

/// <summary>La bandeja de salida (FD-03).</summary>
public static class Outbox
{
    /// <summary>
    /// Anota un aviso en la transacción de quien llama: si el cambio se deshace, el aviso también, y ninguna llamada a un proveedor
    /// retrasa ni rompe la petición (FD-13).
    /// </summary>
    /// <param name="reference">El pedido o la cuenta de la que trata.</param>
    public static Task EnqueueAsync(this DbContext database, string kind, int reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return database.Database.ExecuteSqlAsync($"INSERT INTO dbo.Outbox (Kind, Reference) VALUES ({kind}, {reference})", cancellationToken);
    }

    /// <summary>Anota el aviso salvo que haya otro igual de los últimos cinco minutos.</summary>
    public static Task EnqueueUnlessRecentAsync(this DbContext database, string kind, int reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        return database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.Outbox (Kind, Reference)
            SELECT {kind}, {reference}
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Outbox WITH (UPDLOCK, HOLDLOCK)
                              WHERE Reference = {reference} AND Kind = {kind} AND CreatedAt > DATEADD(MINUTE, -5, SYSUTCDATETIME()))
            """, cancellationToken);
    }
}
