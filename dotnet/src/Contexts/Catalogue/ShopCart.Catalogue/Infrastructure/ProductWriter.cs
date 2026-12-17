using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>Lo que comparten las escrituras de los productos.</summary>
internal sealed class ProductWriter(CatalogueDbContext database)
{
    private static readonly AuditSubject Subject = new("Products", "Product");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, CategoryRules.NotAdministrator, change, cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: la versión que se compara es la que se va a cambiar.</summary>
    public async Task<ProductRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.Products
            .FromSql($"SELECT * FROM dbo.Products WITH (UPDLOCK, ROWLOCK) WHERE IDProduct = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public Task<bool> CategoryIsActiveAsync(int id, CancellationToken cancellationToken) =>
        database.Categories.AnyAsync(category => category.Id == id && category.IsActive, cancellationToken);

    public void Record(int actor, int id, string action, object? previous, object current) =>
        database.Record(actor, Subject, id, action, previous, current);

    // Las mismas claves que escribía FOR JSON en los procedimientos, para que la bitácora se lea igual
    public static object Snapshot(ProductRow row) => new
    {
        IDProduct = row.Id,
        IDCategory = row.CategoryId,
        row.Name,
        row.Description,
        row.LeadTimeDays,
        row.IsActive,
    };
}
