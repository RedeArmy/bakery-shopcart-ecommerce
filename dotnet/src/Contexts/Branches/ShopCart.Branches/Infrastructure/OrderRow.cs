using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Branches.Infrastructure;

/// <summary>Solo las columnas de <c>dbo.Orders</c> que hacen falta para contar los pedidos abiertos de una sucursal.</summary>
internal sealed class OrderRow
{
    public int Id { get; init; }

    public int? BranchId { get; init; }

    public byte StatusId { get; init; }
}

internal sealed class OrderRowConfiguration : IEntityTypeConfiguration<OrderRow>
{
    public void Configure(EntityTypeBuilder<OrderRow> builder)
    {
        builder.ToTable("Orders", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(order => order.Id);
        builder.Property(order => order.Id).HasColumnName("IDOrder");
        builder.Property(order => order.BranchId).HasColumnName("IDBranch");
        builder.Property(order => order.StatusId).HasColumnName("IDOrderStatus");
    }
}
