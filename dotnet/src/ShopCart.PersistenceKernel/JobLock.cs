using Microsoft.EntityFrameworkCore;

namespace ShopCart.PersistenceKernel;

/// <summary>Que un trabajo de fondo lo ejecute una sola réplica a la vez.</summary>
public static class JobLock
{
    /// <summary>
    /// Ejecuta el trabajo si nadie más lo está haciendo. El bloqueo es de sesión y esta conexión no hace otra cosa: el trabajo usa las
    /// suyas, con una transacción por elemento, y si el proceso muere la conexión se cierra y el bloqueo se libera solo.
    /// </summary>
    /// <returns>Falso si otro lo tenía y no se hizo nada.</returns>
    public static async Task<bool> RunExclusivelyAsync(
        this DbContext database, string resource, Func<Task> work, CancellationToken cancellationToken)
    {
        await database.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var taken = (await database.Database.SqlQuery<int>($"""
                DECLARE @Lock INT;
                EXEC @Lock = sys.sp_getapplock @Resource = {resource}, @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = 0;
                SELECT @Lock AS Value;
                """).ToListAsync(cancellationToken))[0];
            if (taken < 0)
            {
                return false;
            }

            try
            {
                await work();
            }
            finally
            {
                await database.Database.ExecuteSqlAsync(
                    $"EXEC sys.sp_releaseapplock @Resource = {resource}, @LockOwner = N'Session'", CancellationToken.None);
            }

            return true;
        }
        finally
        {
            await database.Database.CloseConnectionAsync();
        }
    }
}
