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
/// hash de la contraseña. La cuenta de la aplicación inserta por una vista que solo admite clientes (V0033), así que la base rechaza un rol distinto.
/// </summary>
internal sealed class RegistrationDbContext(DbContextOptions<RegistrationDbContext> options) : DbContext(options)
{
    public DbSet<RegistrationRow> Accounts => Set<RegistrationRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RegistrationRow>(account =>
        {
            // EF solo persiste entidades mapeadas a una tabla: se le da el nombre de la vista, que acepta el INSERT como una tabla
            account.ToTable("VW_Customer_Registrations", "dbo", table => table.ExcludeFromMigrations());
            account.HasKey(row => row.Id);
            account.Property(row => row.Id).HasColumnName("IDUser");
            account.Property(row => row.RoleId).HasColumnName("IDRole");
        });
}
