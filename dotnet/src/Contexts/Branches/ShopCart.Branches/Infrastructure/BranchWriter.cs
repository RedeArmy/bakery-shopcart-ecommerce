using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Branches.Domain;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Branches.Infrastructure;

/// <summary>Lo que comparten las escrituras de las sucursales.</summary>
internal sealed class BranchWriter(BranchesDbContext database)
{
    private static readonly AuditSubject Subject = new("Branches", "Branch");

    public Task<Result<T>> RunAsync<T>(int actor, Func<CancellationToken, Task<Result<T>>> change, CancellationToken cancellationToken) =>
        database.RunAsAdministratorAsync(actor, BranchRules.NotAdministrator, change, cancellationToken);

    /// <summary>Bloquea la fila hasta el final de la transacción: dos cambios de la misma sucursal no se pisan.</summary>
    public async Task<BranchRow?> LockAsync(int id, CancellationToken cancellationToken) =>
        (await database.Branches
            .FromSql($"SELECT * FROM dbo.Branches WITH (UPDLOCK, ROWLOCK) WHERE IDBranch = {id}")
            .AsTracking()
            .ToListAsync(cancellationToken))
        .SingleOrDefault();

    /// <summary>El nombre es único entre las sucursales activas, sin distinguir mayúsculas (la colación).</summary>
    public Task<bool> NameInUseAsync(string name, int? except, CancellationToken cancellationToken) =>
        database.Branches.AnyAsync(branch => branch.Name == name && branch.IsActive && (except == null || branch.Id != except), cancellationToken);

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
    public static object Snapshot(BranchRow row) => new
    {
        IDBranch = row.Id,
        row.Name,
        row.Line1,
        row.Municipality,
        row.Department,
        row.Phone,
        row.OpeningHours,
        row.IsActive,
    };
}
