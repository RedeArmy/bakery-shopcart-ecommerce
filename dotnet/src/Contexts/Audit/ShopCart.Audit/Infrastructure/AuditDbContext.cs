using Microsoft.EntityFrameworkCore;

namespace ShopCart.Audit.Infrastructure;

/// <summary>
/// Vista de lectura de la bitácora. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032): este contexto solo
/// describe lo que lee y nunca crea ni cambia tablas. La bitácora es inmutable y solo la escribe <c>SP_Audit_Record</c>.
/// </summary>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<AuditLogRow> AuditLog => Set<AuditLogRow>();

    public DbSet<AuthorRow> Authors => Set<AuthorRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AuditDbContext).Assembly);
}
