using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Lo que comparten las escrituras de las cuentas bancarias.</summary>
internal sealed class BankAccountWriter(PaymentsDbContext database)
{
    private static readonly AuditSubject Subject = new("Payments", "BankAccount");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, BankAccountRules.NotAdministrator, change, cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: dos cambios de la misma cuenta no se pisan.</summary>
    public async Task<BankAccountRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.BankAccounts
            .FromSql($"SELECT * FROM dbo.BankAccounts WITH (UPDLOCK, ROWLOCK) WHERE IDBankAccount = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    /// <summary>Guarda el cambio. Que el banco y el número no se repitan lo decide la restricción única de la tabla.</summary>
    public async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return false;
        }
    }

    /// <summary>Por qué no se pudo guardar una repetida: si la otra está desactivada, lo que toca es reactivarla.</summary>
    public async Task<DomainError> RepeatedAsync(BankAccountDetails details, int ownId, CancellationToken cancellationToken) =>
        await database.BankAccounts.AsNoTracking().AnyAsync(
            account => account.BankName == details.BankName && account.AccountNumber == details.AccountNumber && account.Id != ownId && !account.IsActive,
            cancellationToken)
            ? BankAccountRules.RemovedBefore
            : BankAccountRules.AlreadyRegistered;

    // La bitácora no guarda el número de cuenta: las mismas claves que escribía el procedimiento
    public Task RecordAsync(int actor, string action, BankAccountRow row, CancellationToken cancellationToken)
    {
        database.Record(actor, Subject, row.Id, action, null, new { row.BankName, row.AccountType, row.IsActive });
        // Quien cambia dónde pagan los clientes no debe poder hacerlo en silencio (SEC-16)
        return database.EnqueueAsync(OutboxKinds.BankAccountChanged, row.Id, cancellationToken);
    }
}
