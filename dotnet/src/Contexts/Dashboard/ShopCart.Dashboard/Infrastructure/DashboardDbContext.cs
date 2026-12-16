using Microsoft.EntityFrameworkCore;

namespace ShopCart.Dashboard.Infrastructure;

/// <summary>
/// Vista de lectura de lo que calculan los reportes del panel. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032):
/// este contexto solo describe lo que lee y nunca crea ni cambia tablas.
/// </summary>
internal sealed class DashboardDbContext(DbContextOptions<DashboardDbContext> options) : DbContext(options)
{
    public DbSet<OrderRow> Orders => Set<OrderRow>();

    public DbSet<OrderLineRow> OrderLines => Set<OrderLineRow>();

    public DbSet<ReturnRow> Returns => Set<ReturnRow>();

    public DbSet<ReturnLineRow> ReturnLines => Set<ReturnLineRow>();

    public DbSet<CartRow> Carts => Set<CartRow>();

    public DbSet<CartItemRow> CartItems => Set<CartItemRow>();

    public DbSet<VariantRow> Variants => Set<VariantRow>();

    public DbSet<ProductRow> Products => Set<ProductRow>();

    public DbSet<CategoryRow> Categories => Set<CategoryRow>();

    public DbSet<PaymentRow> Payments => Set<PaymentRow>();

    public DbSet<PaymentMethodRow> PaymentMethods => Set<PaymentMethodRow>();

    public DbSet<SettingRow> Settings => Set<SettingRow>();

    public DbSet<CustomerRow> Customers => Set<CustomerRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DashboardDbContext).Assembly);
}
