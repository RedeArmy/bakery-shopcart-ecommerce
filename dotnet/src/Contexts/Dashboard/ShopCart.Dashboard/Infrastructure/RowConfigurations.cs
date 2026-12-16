using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Dashboard.Infrastructure;

internal sealed class OrderRowConfiguration : IEntityTypeConfiguration<OrderRow>
{
    public void Configure(EntityTypeBuilder<OrderRow> builder)
    {
        builder.ToTable("Orders", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDOrder");
        builder.Property(row => row.StatusId).HasColumnName("IDOrderStatus");
        builder.Property(row => row.Total).HasColumnName("Total").HasPrecision(18, 2);
        builder.Property(row => row.PaidAt).HasColumnName("PaidAt");
    }
}

internal sealed class OrderLineRowConfiguration : IEntityTypeConfiguration<OrderLineRow>
{
    public void Configure(EntityTypeBuilder<OrderLineRow> builder)
    {
        builder.ToTable("OrderLines", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDOrderLine");
        builder.Property(row => row.OrderId).HasColumnName("IDOrder");
        builder.Property(row => row.VariantId).HasColumnName("IDVariant");
        builder.Property(row => row.CategoryId).HasColumnName("IDCategory");
        builder.Property(row => row.Quantity).HasColumnName("Quantity");
        builder.Property(row => row.ReturnedQuantity).HasColumnName("ReturnedQuantity");
        builder.Property(row => row.LineTotal).HasColumnName("LineTotal").HasPrecision(18, 2);
    }
}

internal sealed class ReturnRowConfiguration : IEntityTypeConfiguration<ReturnRow>
{
    public void Configure(EntityTypeBuilder<ReturnRow> builder)
    {
        builder.ToTable("Returns", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDReturn");
        builder.Property(row => row.OrderId).HasColumnName("IDOrder");
        builder.Property(row => row.RefundAmount).HasColumnName("RefundAmount").HasPrecision(18, 2);
    }
}

internal sealed class ReturnLineRowConfiguration : IEntityTypeConfiguration<ReturnLineRow>
{
    public void Configure(EntityTypeBuilder<ReturnLineRow> builder)
    {
        builder.ToTable("ReturnLines", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => new { row.ReturnId, row.OrderLineId });
        builder.Property(row => row.ReturnId).HasColumnName("IDReturn");
        builder.Property(row => row.OrderLineId).HasColumnName("IDOrderLine");
        builder.Property(row => row.RefundAmount).HasColumnName("RefundAmount").HasPrecision(18, 2);
    }
}

internal sealed class CartRowConfiguration : IEntityTypeConfiguration<CartRow>
{
    public void Configure(EntityTypeBuilder<CartRow> builder)
    {
        builder.ToTable("Carts", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDCart");
        builder.Property(row => row.UserId).HasColumnName("IDUser");
        builder.Property(row => row.Status).HasColumnName("Status");
        builder.Property(row => row.LastActivityAt).HasColumnName("LastActivityAt");
    }
}

internal sealed class CartItemRowConfiguration : IEntityTypeConfiguration<CartItemRow>
{
    public void Configure(EntityTypeBuilder<CartItemRow> builder)
    {
        // La clave de la tabla (IDCartItem) no está concedida y un reporte no la necesita: la línea se identifica por carrito y variante
        builder.ToTable("CartItems", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => new { row.CartId, row.VariantId });
        builder.Property(row => row.CartId).HasColumnName("IDCart");
        builder.Property(row => row.VariantId).HasColumnName("IDVariant");
        builder.Property(row => row.Quantity).HasColumnName("Quantity");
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
        builder.Property(row => row.Price).HasColumnName("Price").HasPrecision(18, 2);
    }
}

internal sealed class ProductRowConfiguration : IEntityTypeConfiguration<ProductRow>
{
    public void Configure(EntityTypeBuilder<ProductRow> builder)
    {
        builder.ToTable("Products", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDProduct");
        builder.Property(row => row.Name).HasColumnName("Name");
    }
}

internal sealed class CategoryRowConfiguration : IEntityTypeConfiguration<CategoryRow>
{
    public void Configure(EntityTypeBuilder<CategoryRow> builder)
    {
        builder.ToTable("Categories", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDCategory");
        builder.Property(row => row.Name).HasColumnName("Name");
    }
}

internal sealed class PaymentRowConfiguration : IEntityTypeConfiguration<PaymentRow>
{
    public void Configure(EntityTypeBuilder<PaymentRow> builder)
    {
        builder.ToTable("Payments", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDPayment");
        builder.Property(row => row.PaymentMethodId).HasColumnName("IDPaymentMethod");
        builder.Property(row => row.PaymentStatusId).HasColumnName("IDPaymentStatus");
    }
}

internal sealed class PaymentMethodRowConfiguration : IEntityTypeConfiguration<PaymentMethodRow>
{
    public void Configure(EntityTypeBuilder<PaymentMethodRow> builder)
    {
        builder.ToTable("PaymentMethods", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDPaymentMethod");
        builder.Property(row => row.Kind).HasColumnName("Kind");
    }
}

internal sealed class SettingRowConfiguration : IEntityTypeConfiguration<SettingRow>
{
    public void Configure(EntityTypeBuilder<SettingRow> builder)
    {
        builder.ToTable("Configuration", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Key);
        builder.Property(row => row.Key).HasColumnName("SettingKey");
        builder.Property(row => row.Value).HasColumnName("SettingValue");
    }
}

internal sealed class CustomerRowConfiguration : IEntityTypeConfiguration<CustomerRow>
{
    public void Configure(EntityTypeBuilder<CustomerRow> builder)
    {
        builder.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDUser");
        builder.Property(row => row.FullName).HasColumnName("FullName");
        builder.Property(row => row.Email).HasColumnName("Email");
    }
}
