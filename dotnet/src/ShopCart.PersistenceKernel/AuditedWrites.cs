using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopCart.SharedKernel;

namespace ShopCart.PersistenceKernel;

/// <summary>Una entrada de la bitácora. Solo se inserta: la cuenta de la aplicación no puede cambiarlas ni borrarlas.</summary>
public sealed class AuditRow
{
    public long Id { get; set; }

    public string Module { get; set; } = string.Empty;

    public string EntityName { get; set; } = string.Empty;

    public string EntityKey { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? PreviousValue { get; set; }

    public string? NewValue { get; set; }

    public int? UserId { get; set; }
}

/// <summary>Las columnas de una cuenta que dicen si puede administrar; al escribir no se lee nada más de ella.</summary>
public sealed class ActorRow
{
    public int Id { get; set; }

    public byte RoleId { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>A qué se refiere una entrada de la bitácora.</summary>
public sealed record AuditSubject(string Module, string EntityName);

/// <summary>Las piezas comunes de una escritura del administrador, que antes repetía cada procedimiento.</summary>
public static class AuditedWrites
{
    // El rol 3 es Administrator (semilla S0001)
    // El 2 es Operator: el personal son los dos, seguidos, y el 1 es el cliente
    private const byte OperatorRole = 2;
    private const byte AdministratorRole = 3;

    /// <summary>Describe las tablas comunes en el modelo de un contexto que escribe.</summary>
    public static ModelBuilder MapAuditedWrites(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditRow>(entry =>
        {
            entry.ToTable("AuditLog", "dbo", table => table.ExcludeFromMigrations());
            entry.HasKey(row => row.Id);
            entry.Property(row => row.Id).HasColumnName("IDAuditLog").ValueGeneratedOnAdd();
            entry.Property(row => row.UserId).HasColumnName("IDUser");
        });
        modelBuilder.Entity<ActorRow>(actor =>
        {
            actor.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
            actor.HasKey(row => row.Id);
            actor.Property(row => row.Id).HasColumnName("IDUser");
            actor.Property(row => row.RoleId).HasColumnName("IDRole");
        });
        return modelBuilder;
    }

    /// <summary>
    /// Ejecuta el cambio en una transacción, que solo se confirma si termina bien. El middleware ya controla el rol; comprobar aquí
    /// que la cuenta sigue siendo un administrador activo es la segunda línea de defensa (un token dura más que una desactivación).
    /// </summary>
    public static Task<Result<T>> RunAsAdministratorAsync<T>(
        this DbContext database,
        int actor,
        DomainError notAdministrator,
        Func<CancellationToken, Task<Result<T>>> change,
        CancellationToken cancellationToken) =>
        database.RunAsRoleAsync(actor, AdministratorRole, notAdministrator, change, cancellationToken);

    /// <summary>Lo mismo para lo que también hace un operador, como mover las existencias.</summary>
    public static Task<Result<T>> RunAsStaffAsync<T>(
        this DbContext database,
        int actor,
        DomainError notStaff,
        Func<CancellationToken, Task<Result<T>>> change,
        CancellationToken cancellationToken) =>
        database.RunAsRoleAsync(actor, OperatorRole, notStaff, change, cancellationToken);

    private static Task<Result<T>> RunAsRoleAsync<T>(
        this DbContext database,
        int actor,
        byte minimumRole,
        DomainError refusal,
        Func<CancellationToken, Task<Result<T>>> change,
        CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(token);
            var isAllowed = await database.Set<ActorRow>().AnyAsync(
                user => user.Id == actor && user.RoleId >= minimumRole && user.RoleId <= AdministratorRole && user.IsActive, token);
            if (!isAllowed)
            {
                return Result.Failure<T>(refusal);
            }

            var result = await change(token);
            if (result.IsSuccess)
            {
                await database.SaveChangesAsync(token);
                await transaction.CommitAsync(token);
            }

            return result;
        }, cancellationToken);

    /// <summary>Anota el cambio; se guarda en la misma transacción. Las claves del JSON son las que escribía FOR JSON.</summary>
    public static void Record(this DbContext database, int? actor, AuditSubject subject, int key, string action, object? previous, object current) =>
        database.Set<AuditRow>().Add(new AuditRow
        {
            Module = subject.Module,
            EntityName = subject.EntityName,
            EntityKey = key.ToString(CultureInfo.InvariantCulture),
            Action = action,
            PreviousValue = previous is null ? null : JsonSerializer.Serialize(previous),
            NewValue = JsonSerializer.Serialize(current),
            UserId = actor,
        });
}
