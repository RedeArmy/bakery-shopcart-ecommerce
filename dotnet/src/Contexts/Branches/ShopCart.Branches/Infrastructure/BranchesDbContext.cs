using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Branches.Infrastructure;

/// <summary>
/// Las tablas que usa el contexto. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032): nunca se usa para crear
/// ni cambiar tablas, y la cuenta de la aplicación solo escribe lo que V0029 le concede (sucursales y entradas de la bitácora).
/// </summary>
internal sealed class BranchesDbContext(DbContextOptions<BranchesDbContext> options) : DbContext(options)
{
    public DbSet<BranchRow> Branches => Set<BranchRow>();

    public DbSet<OrderRow> Orders => Set<OrderRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BranchesDbContext).Assembly).MapAuditedWrites();
}
