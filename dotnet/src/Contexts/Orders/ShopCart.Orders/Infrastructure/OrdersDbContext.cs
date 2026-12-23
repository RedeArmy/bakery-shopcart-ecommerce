using Microsoft.EntityFrameworkCore;

namespace ShopCart.Orders.Infrastructure;

/// <summary>
/// Lectura de los pedidos. El esquema lo crean los scripts V* (ADR-0032): este contexto solo describe las columnas que lee, que son
/// las que su rol tiene concedidas.
/// </summary>
internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<OrderRow> Orders => Set<OrderRow>();

    public DbSet<OrderLineRow> Lines => Set<OrderLineRow>();

    public DbSet<OrderStatusRow> Statuses => Set<OrderStatusRow>();

    public DbSet<OrderHistoryRow> History => Set<OrderHistoryRow>();

    public DbSet<PaymentRow> Payments => Set<PaymentRow>();

    public DbSet<PaymentStatusRow> PaymentStatuses => Set<PaymentStatusRow>();

    public DbSet<PaymentHistoryRow> PaymentHistory => Set<PaymentHistoryRow>();

    public DbSet<BuyerRow> Users => Set<BuyerRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderRow>(order =>
        {
            order.ToTable("Orders", "dbo", table => table.ExcludeFromMigrations());
            order.HasKey(row => row.Id);
            order.Property(row => row.Id).HasColumnName("IDOrder");
            order.Property(row => row.UserId).HasColumnName("IDUser");
            order.Property(row => row.StatusId).HasColumnName("IDOrderStatus");
            order.Property(row => row.BranchId).HasColumnName("IDBranch");
        });
        modelBuilder.Entity<OrderLineRow>(line =>
        {
            line.ToTable("OrderLines", "dbo", table => table.ExcludeFromMigrations());
            line.HasKey(row => row.Id);
            line.Property(row => row.Id).HasColumnName("IDOrderLine");
            line.Property(row => row.OrderId).HasColumnName("IDOrder");
            line.Property(row => row.VariantId).HasColumnName("IDVariant");
            line.Property(row => row.Sku).HasColumnName("SKU");
        });
        modelBuilder.Entity<OrderStatusRow>(status =>
        {
            status.ToTable("OrderStatuses", "dbo", table => table.ExcludeFromMigrations());
            status.HasKey(row => row.Id);
            status.Property(row => row.Id).HasColumnName("IDOrderStatus");
        });
        modelBuilder.Entity<OrderHistoryRow>(history =>
        {
            history.ToTable("OrderStatusHistory", "dbo", table => table.ExcludeFromMigrations());
            history.HasKey(row => row.Id);
            history.Property(row => row.Id).HasColumnName("IDOrderStatusHistory");
            history.Property(row => row.OrderId).HasColumnName("IDOrder");
            history.Property(row => row.PreviousStatusId).HasColumnName("IDPreviousStatus");
            history.Property(row => row.NewStatusId).HasColumnName("IDNewStatus");
        });
        modelBuilder.Entity<PaymentRow>(payment =>
        {
            payment.ToTable("Payments", "dbo", table => table.ExcludeFromMigrations());
            payment.HasKey(row => row.Id);
            payment.Property(row => row.Id).HasColumnName("IDPayment");
            payment.Property(row => row.OrderId).HasColumnName("IDOrder");
            payment.Property(row => row.StatusId).HasColumnName("IDPaymentStatus");
        });
        modelBuilder.Entity<PaymentStatusRow>(status =>
        {
            status.ToTable("PaymentStatuses", "dbo", table => table.ExcludeFromMigrations());
            status.HasKey(row => row.Id);
            status.Property(row => row.Id).HasColumnName("IDPaymentStatus");
        });
        modelBuilder.Entity<PaymentHistoryRow>(history =>
        {
            history.ToTable("PaymentStatusHistory", "dbo", table => table.ExcludeFromMigrations());
            history.HasKey(row => row.Id);
            history.Property(row => row.Id).HasColumnName("IDPaymentStatusHistory");
            history.Property(row => row.PaymentId).HasColumnName("IDPayment");
            history.Property(row => row.NewStatusId).HasColumnName("IDNewStatus");
        });
        modelBuilder.Entity<BuyerRow>(user =>
        {
            user.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
            user.HasKey(row => row.Id);
            user.Property(row => row.Id).HasColumnName("IDUser");
            user.Property(row => row.RoleId).HasColumnName("IDRole");
        });
    }
}
