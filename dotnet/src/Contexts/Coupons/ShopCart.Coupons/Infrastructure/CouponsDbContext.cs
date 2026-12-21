using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Coupons.Infrastructure;

/// <summary>
/// Los cupones. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo puede
/// cambiar lo que la administración edita: ni el código ni los usos (V0042). Un cupón nuevo entra por una vista sin los usos (V0044).
/// </summary>
internal sealed class CouponsDbContext(DbContextOptions<CouponsDbContext> options) : DbContext(options)
{
    public DbSet<CouponRow> Coupons => Set<CouponRow>();

    public DbSet<CouponCreationRow> Creations => Set<CouponCreationRow>();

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
        });
        modelBuilder.Entity<CouponCreationRow>(creation =>
        {
            creation.ToTable("VW_Coupon_Creations", "dbo", table => table.ExcludeFromMigrations());
            creation.HasKey(row => row.Id);
            creation.Property(row => row.Id).HasColumnName("IDCoupon").ValueGeneratedOnAdd();
            creation.Property(row => row.CategoryId).HasColumnName("IDCategory");
            creation.Property(row => row.Value).HasPrecision(18, 2);
            creation.Property(row => row.MinimumAmount).HasPrecision(18, 2);
        });
        modelBuilder.Entity<CategoryRef>(category =>
        {
            category.ToView("Categories", "dbo");
            category.HasKey(row => row.Id);
            category.Property(row => row.Id).HasColumnName("IDCategory");
        });
    }
}
