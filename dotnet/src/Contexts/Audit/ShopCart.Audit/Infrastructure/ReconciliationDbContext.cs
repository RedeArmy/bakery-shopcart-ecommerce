using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Audit.Infrastructure;

/// <summary>Lo que escribe la conciliación: solo la entrada de la bitácora. Las vistas se leen con SQL directo.</summary>
internal sealed class ReconciliationDbContext(DbContextOptions<ReconciliationDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.MapAuditedWrites();
}
