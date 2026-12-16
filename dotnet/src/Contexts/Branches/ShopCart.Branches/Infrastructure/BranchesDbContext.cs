using Microsoft.EntityFrameworkCore;

namespace ShopCart.Branches.Infrastructure;

/// <summary>
/// Vista de lectura de las tablas que usa el contexto. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032),
/// así que este contexto solo describe lo que lee y nunca se usa para crear ni cambiar tablas.
/// </summary>
internal sealed class BranchesDbContext(DbContextOptions<BranchesDbContext> options) : DbContext(options)
{
    public DbSet<BranchRow> Branches => Set<BranchRow>();

    public DbSet<OrderRow> Orders => Set<OrderRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BranchesDbContext).Assembly);
}
