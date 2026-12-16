using Microsoft.EntityFrameworkCore;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>
/// Vista de lectura de las tablas del catálogo. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032):
/// este contexto solo describe lo que lee y nunca crea ni cambia tablas.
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
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogueDbContext).Assembly);
}
