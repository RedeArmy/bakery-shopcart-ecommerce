using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopCart.Payments.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Lo común de las escrituras: la transacción, la comprobación del administrador y la bitácora.</summary>
internal sealed class PaymentMethodWriter(PaymentsDbContext database)
{
    // El rol 3 es Administrator (semilla S0001)
    private const byte AdministratorRole = 3;

    /// <summary>
    /// Ejecuta el cambio en una transacción, que solo se confirma si termina bien. El middleware ya controla el rol; comprobar aquí
    /// que la cuenta sigue siendo un administrador activo es la segunda línea de defensa (un token dura más que una desactivación).
    /// </summary>
    public async Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        await database.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(token);
            var isAdministrator = await database.Actors.AnyAsync(
                user => user.Id == actor && user.RoleId == AdministratorRole && user.IsActive, token);
            if (!isAdministrator)
            {
                return Result.Failure<T>(PaymentMethodRules.NotAdministrator);
            }

            var result = await change(token);
            if (result.IsSuccess)
            {
                await database.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }

            return result;
        }, cancellationToken);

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
        database.Audit.Add(new AuditRow
        {
            Module = "PaymentMethods",
            EntityName = "PaymentMethod",
            EntityKey = id.ToString(CultureInfo.InvariantCulture),
            Action = action,
            PreviousValue = previous is null ? null : JsonSerializer.Serialize(previous),
            NewValue = JsonSerializer.Serialize(current),
            UserId = actor,
        });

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
