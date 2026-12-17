using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>
/// Las tablas del catálogo. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032): este contexto nunca crea ni
/// cambia tablas, y solo escribe lo que la cuenta de la aplicación tiene concedido (categorías, V0026; productos, V0027; variantes y sus atributos, V0028; y la bitácora).
/// </summary>
internal sealed class CatalogueDbContext(DbContextOptions<CatalogueDbContext> options) : DbContext(options)
{
    public DbSet<CategoryRow> Categories => Set<CategoryRow>();

    public DbSet<ProductRow> Products => Set<ProductRow>();

    public DbSet<ProductImageRow> ProductImages => Set<ProductImageRow>();

    public DbSet<VariantRow> Variants => Set<VariantRow>();

    public DbSet<AttributeRow> Attributes => Set<AttributeRow>();

    public DbSet<VariantAttributeRow> VariantAttributes => Set<VariantAttributeRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.MapAuditedWrites().ApplyConfigurationsFromAssembly(typeof(CatalogueDbContext).Assembly);
}
