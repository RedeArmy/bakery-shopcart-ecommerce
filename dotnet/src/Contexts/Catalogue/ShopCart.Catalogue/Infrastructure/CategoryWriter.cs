using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>Lo que comparten las escrituras de las categorías.</summary>
internal sealed class CategoryWriter(CatalogueDbContext database)
{
    private static readonly AuditSubject Subject = new("Categories", "Category");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, CategoryRules.NotAdministrator, change, cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: dos cambios de la misma categoría no se pisan.</summary>
    public async Task<CategoryRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.Categories
            .FromSql($"SELECT * FROM dbo.Categories WITH (UPDLOCK, ROWLOCK) WHERE IDCategory = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    public Task<bool> ActiveExistsAsync(int id, CancellationToken cancellationToken) =>
        database.Categories.AnyAsync(category => category.Id == id && category.IsActive, cancellationToken);

    /// <summary>El nombre es único entre todas las categorías, también las desactivadas, sin distinguir mayúsculas (la colación).</summary>
    public Task<bool> NameInUseAsync(string name, int? except, CancellationToken cancellationToken) =>
        database.Categories.AnyAsync(category => category.Name == name && (except == null || category.Id != except), cancellationToken);

    /// <summary>Guarda el cambio. Dos altas simultáneas pasan la comprobación del nombre: el índice único decide cuál gana.</summary>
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

    // Las mismas claves que escribía FOR JSON en los procedimientos, para que la bitácora se lea igual
    public static object Snapshot(CategoryRow row) => new
    {
        IDCategory = row.Id,
        IDParentCategory = row.ParentId,
        row.Name,
        row.Description,
        row.IsActive,
    };
}
