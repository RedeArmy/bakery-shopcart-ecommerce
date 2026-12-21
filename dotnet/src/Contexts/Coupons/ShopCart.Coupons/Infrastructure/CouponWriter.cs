using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Coupons.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Coupons.Infrastructure;

/// <summary>Lo que comparten las escrituras de los cupones.</summary>
internal sealed class CouponWriter(CouponsDbContext database)
{
    private static readonly AuditSubject Subject = new("Coupons", "Coupon");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, CouponRules.NotAdministrator, change, cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: dos cambios del mismo cupón no se pisan.</summary>
    public async Task<CouponRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.Coupons
            .FromSql($"SELECT * FROM dbo.Coupons WITH (UPDLOCK, ROWLOCK) WHERE IDCoupon = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public Task<bool> ActiveCategoryExistsAsync(int id, CancellationToken cancellationToken) =>
        database.Categories
            .FromSql($"SELECT IDCategory, IsActive FROM dbo.Categories WHERE IDCategory = {id} AND IsActive = 1")
            .AnyAsync(cancellationToken);

    /// <summary>Guarda el cambio. Dos altas simultáneas con el mismo código pasan la comprobación: el índice único decide cuál gana.</summary>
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

    public void Record(int actor, int id, string action, object? previous, object current) =>
        database.Record(actor, Subject, id, action, previous, current);

    /// <summary>Los importes de la bitácora son texto con dos decimales (ADR-0020).</summary>
    public static string Text(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);

    // Las mismas claves y el mismo orden que escribía FOR JSON en los procedimientos, para que la bitácora se lea igual. Las fechas
    // son las de FOR JSON: sin zona y con los milisegundos que la columna guarda
    public static IReadOnlyDictionary<string, object?> Snapshot(CouponRow row, bool withNulls = true)
    {
        var fields = new List<KeyValuePair<string, object?>>
        {
            new("IDCoupon", row.Id),
            new("Code", row.Code),
            new("Type", row.Type),
            new("Value", Text(row.Value)),
            new("MinimumAmount", Text(row.MinimumAmount)),
            new("StartsAt", Instant(row.StartsAt)),
            new("EndsAt", Instant(row.EndsAt)),
            new("TotalUsageLimit", row.TotalUsageLimit),
            new("PerCustomerUsageLimit", row.PerCustomerUsageLimit),
            new("IDCategory", row.CategoryId),
            new("IsActive", row.IsActive),
        };
        return fields.Where(field => withNulls || field.Value is not null).ToDictionary(field => field.Key, field => field.Value);
    }

    /// <summary>La foto de un cupón recién creado: sus usos son cero.</summary>
    public static IReadOnlyDictionary<string, object?> Snapshot(CouponCreationRow row) =>
        Snapshot(new CouponRow
        {
            Id = row.Id,
            Code = row.Code,
            Type = row.Type,
            Value = row.Value,
            MinimumAmount = row.MinimumAmount,
            StartsAt = row.StartsAt,
            EndsAt = row.EndsAt,
            TotalUsageLimit = row.TotalUsageLimit,
            PerCustomerUsageLimit = row.PerCustomerUsageLimit,
            CategoryId = row.CategoryId,
            IsActive = row.IsActive,
        });

    // FOR JSON omite la fracción cuando los milisegundos son cero y, si no, escribe los tres dígitos
    private static string Instant(DateTime value) =>
        value.ToString(value.Millisecond == 0 ? "yyyy-MM-dd'T'HH:mm:ss" : "yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture);
}
