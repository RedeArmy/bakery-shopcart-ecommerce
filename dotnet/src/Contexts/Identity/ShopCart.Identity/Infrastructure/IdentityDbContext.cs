using Microsoft.EntityFrameworkCore;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Las cuentas y las direcciones de los clientes. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032): este
/// contexto nunca crea ni cambia tablas. De <c>dbo.Users</c> solo se mapean las columnas que V0022 concede a la cuenta de la
/// aplicación, así que el hash de la contraseña no puede leerse ni por error; solo escribe las direcciones (V0029).
/// </summary>
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options) : DbContext(options)
{
    public DbSet<UserRow> Users => Set<UserRow>();

    public DbSet<RoleRow> Roles => Set<RoleRow>();

    public DbSet<AddressRow> Addresses => Set<AddressRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);
}
