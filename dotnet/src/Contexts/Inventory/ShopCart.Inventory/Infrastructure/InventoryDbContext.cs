using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Inventory.Infrastructure;

/// <summary>
/// El libro de inventario. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo
/// puede insertar movimientos, cambiar las existencias físicas y anotar en la bitácora (V0040).
/// </summary>
internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public DbSet<StockRow> Stock => Set<StockRow>();

    public DbSet<MovementRow> Movements => Set<MovementRow>();

    public DbSet<MovementTypeRow> MovementTypes => Set<MovementTypeRow>();

    public DbSet<AuthorRow> Authors => Set<AuthorRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.MapAuditedWrites();
        modelBuilder.Entity<StockRow>(stock =>
        {
            // La tabla tiene RowVer, que no se mapea: el cambio se hace con el bloqueo de la fila, no con concurrencia optimista
            stock.ToTable("Variants", "dbo", table => table.ExcludeFromMigrations());
            stock.HasKey(row => row.Id);
            stock.Property(row => row.Id).HasColumnName("IDVariant");
            stock.Property(row => row.StockHolderId).HasColumnName("IDStockHolder");
            stock.Property(row => row.OnHand).HasColumnName("OnHandStock");
            stock.Property(row => row.Reserved).HasColumnName("ReservedStock");
        });
        modelBuilder.Entity<MovementRow>(movement =>
        {
            movement.ToTable("InventoryMovements", "dbo", table =>
            {
                table.ExcludeFromMigrations();
                // Con un disparador en la tabla, EF no puede leer la identidad con OUTPUT
                table.HasTrigger("TR_InventoryMovements_Immutable");
            });
            movement.HasKey(row => row.Id);
            movement.Property(row => row.Id).HasColumnName("IDInventoryMovement").ValueGeneratedOnAdd();
            movement.Property(row => row.VariantId).HasColumnName("IDVariant");
            movement.Property(row => row.TypeId).HasColumnName("IDInventoryMovementType");
            movement.Property(row => row.UserId).HasColumnName("IDUser");
            movement.Property(row => row.OrderId).HasColumnName("IDOrder");
        });
        modelBuilder.Entity<MovementTypeRow>(type =>
        {
            type.ToTable("InventoryMovementTypes", "dbo", table => table.ExcludeFromMigrations());
            type.HasKey(row => row.Id);
            type.Property(row => row.Id).HasColumnName("IDInventoryMovementType");
        });
        modelBuilder.Entity<AuthorRow>(author =>
        {
            // ActorRow ya mapea dbo.Users con la misma clave: las dos entidades comparten la tabla sin relacionarse
            author.ToView("Users", "dbo");
            author.HasKey(row => row.Id);
            author.Property(row => row.Id).HasColumnName("IDUser");
        });
    }
}
