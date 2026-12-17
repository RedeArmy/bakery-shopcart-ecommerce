using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Lo que comparten las escrituras de los métodos de pago.</summary>
internal sealed class PaymentMethodWriter(PaymentsDbContext database)
{
    private static readonly AuditSubject Subject = new("PaymentMethods", "PaymentMethod");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, PaymentMethodRules.NotAdministrator, change, cancellationToken);

    /// <summary>El título que ve el cliente, comparado como lo hace la base (sin distinguir mayúsculas), entre los métodos activos.</summary>
    public Task<bool> TitleInUseAsync(string title, byte? except, CancellationToken cancellationToken) =>
        database.PaymentMethods.AnyAsync(
            method => (method.Title ?? method.Name) == title && method.IsActive && (except == null || method.Id != except),
            cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: dos cambios del mismo método no se pisan.</summary>
    public async Task<PaymentMethodRow?> LockAsync(byte id, CancellationToken cancellationToken) =>
        (await database.PaymentMethods
            .FromSql($"SELECT * FROM dbo.PaymentMethods WITH (UPDLOCK, ROWLOCK) WHERE IDPaymentMethod = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public void Record(int actor, byte id, string action, object? previous, object current) =>
        database.Record(actor, Subject, id, action, previous, current);

    // Las mismas claves que escribía FOR JSON en los procedimientos, para que la bitácora se lea igual
    public static object Snapshot(PaymentMethodRow row) => new
    {
        IDPaymentMethod = row.Id,
        row.Title,
        row.Description,
        row.AppliesToDelivery,
        row.AppliesToPickup,
        row.IsActive,
    };
}
