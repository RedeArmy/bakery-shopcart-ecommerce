using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Coupons.Infrastructure;

/// <summary>
/// Los cupones. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo puede
/// cambiar lo que la administración edita: ni el código ni los usos (V0042).
/// </summary>
internal sealed class CouponsDbContext(DbContextOptions<CouponsDbContext> options) : DbContext(options)
{
    public DbSet<CouponRow> Coupons => Set<CouponRow>();

    public DbSet<CategoryRef> Categories => Set<CategoryRef>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.MapAuditedWrites();
        modelBuilder.Entity<CouponRow>(coupon =>
        {
            coupon.ToTable("Coupons", "dbo", table => table.ExcludeFromMigrations());
            coupon.HasKey(row => row.Id);
            coupon.Property(row => row.Id).HasColumnName("IDCoupon");
            coupon.Property(row => row.CategoryId).HasColumnName("IDCategory");
            coupon.Property(row => row.Value).HasPrecision(18, 2);
            coupon.Property(row => row.MinimumAmount).HasPrecision(18, 2);
            // La base pone los usos en cero al crear: el INSERT no los menciona
            coupon.Property(row => row.UsageCount).HasDefaultValue(0);
        });
        modelBuilder.Entity<CategoryRef>(category =>
        {
            category.ToView("Categories", "dbo");
            category.HasKey(row => row.Id);
            category.Property(row => row.Id).HasColumnName("IDCategory");
        });
    }
}
