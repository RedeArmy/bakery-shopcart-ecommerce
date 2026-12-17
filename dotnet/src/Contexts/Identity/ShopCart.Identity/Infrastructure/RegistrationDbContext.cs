using Microsoft.EntityFrameworkCore;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Una cuenta nueva. Las demás columnas toman su valor por defecto en la base.</summary>
internal sealed class RegistrationRow
{
    public int Id { get; set; }

    public byte RoleId { get; init; }

    public string Email { get; init; } = string.Empty;

    public string PasswordHash { get; init; } = string.Empty;

    public string FullName { get; init; } = string.Empty;

    public string? Phone { get; init; }
}

/// <summary>
/// El alta de una cuenta, aparte de <see cref="IdentityDbContext"/> para que el modelo que lee las cuentas siga sin conocer el
/// hash de la contraseña. La cuenta de la aplicación puede insertarlo (V0030), pero no leerlo.
/// </summary>
internal sealed class RegistrationDbContext(DbContextOptions<RegistrationDbContext> options) : DbContext(options)
{
    public DbSet<RegistrationRow> Accounts => Set<RegistrationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RegistrationRow>(account =>
        {
            account.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
            account.HasKey(row => row.Id);
            account.Property(row => row.Id).HasColumnName("IDUser");
            account.Property(row => row.RoleId).HasColumnName("IDRole");
        });
}
