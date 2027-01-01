using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Catalogue.Infrastructure;

internal sealed class CategoryRowConfiguration : IEntityTypeConfiguration<CategoryRow>
{
    public void Configure(EntityTypeBuilder<CategoryRow> builder)
    {
        builder.ToTable("Categories", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDCategory");
        builder.Property(row => row.ParentId).HasColumnName("IDParentCategory");
        builder.Property(row => row.Name).HasColumnName("Name");
        builder.Property(row => row.Description).HasColumnName("Description");
        builder.Property(row => row.IsActive).HasColumnName("IsActive");
    }
}

internal sealed class ProductRowConfiguration : IEntityTypeConfiguration<ProductRow>
{
    public void Configure(EntityTypeBuilder<ProductRow> builder)
    {
        builder.ToTable("Products", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDProduct");
        builder.Property(row => row.CategoryId).HasColumnName("IDCategory");
        builder.Property(row => row.Name).HasColumnName("Name");
        builder.Property(row => row.Description).HasColumnName("Description");
        builder.Property(row => row.LeadTimeDays).HasColumnName("LeadTimeDays");
        builder.Property(row => row.IsActive).HasColumnName("IsActive");
        builder.Property(row => row.RowVersion).HasColumnName("RowVer").IsRowVersion();
    }
}

internal sealed class ProductImageRowConfiguration : IEntityTypeConfiguration<ProductImageRow>
{
    public void Configure(EntityTypeBuilder<ProductImageRow> builder)
    {
        builder.ToTable("ProductImages", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDProductImage");
        builder.Property(row => row.ProductId).HasColumnName("IDProduct");
        builder.Property(row => row.Url).HasColumnName("Url");
        builder.Property(row => row.Kind).HasColumnName("Kind");
        builder.Property(row => row.SortOrder).HasColumnName("SortOrder");
        builder.Property(row => row.IsPrimary).HasColumnName("IsPrimary");
        builder.Property(row => row.AltText).HasColumnName("AltText");
        builder.Property(row => row.StorageKey).HasColumnName("StorageKey");
    }
}

internal sealed class VariantRowConfiguration : IEntityTypeConfiguration<VariantRow>
{
    public void Configure(EntityTypeBuilder<VariantRow> builder)
    {
        builder.ToTable("Variants", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDVariant");
        builder.Property(row => row.ProductId).HasColumnName("IDProduct");
        builder.Property(row => row.Sku).HasColumnName("SKU");
        builder.Property(row => row.Price).HasColumnName("Price").HasPrecision(18, 2);
        builder.Property(row => row.OnHandStock).HasColumnName("OnHandStock");
        builder.Property(row => row.ReservedStock).HasColumnName("ReservedStock");
        builder.Property(row => row.UnitsPerPack).HasColumnName("UnitsPerPack");
        builder.Property(row => row.StockVariantId).HasColumnName("IDStockVariant");
        builder.Property(row => row.StockHolderId).HasColumnName("IDStockHolder").ValueGeneratedOnAddOrUpdate();
        builder.Property(row => row.IsActive).HasColumnName("IsActive");
    }
}

internal sealed class AttributeRowConfiguration : IEntityTypeConfiguration<AttributeRow>
{
    public void Configure(EntityTypeBuilder<AttributeRow> builder)
    {
        builder.ToTable("Attributes", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDAttribute");
        builder.Property(row => row.Name).HasColumnName("Name");
    }
}

internal sealed class VariantAttributeRowConfiguration : IEntityTypeConfiguration<VariantAttributeRow>
{
    public void Configure(EntityTypeBuilder<VariantAttributeRow> builder)
    {
        builder.ToTable("VariantAttributes", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => new { row.VariantId, row.AttributeId });
        builder.Property(row => row.VariantId).HasColumnName("IDVariant");
        builder.Property(row => row.AttributeId).HasColumnName("IDAttribute");
        builder.Property(row => row.Value).HasColumnName("Value");
    }
}
