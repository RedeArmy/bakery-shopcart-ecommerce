using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Identity.Infrastructure;

internal sealed class UserRowConfiguration : IEntityTypeConfiguration<UserRow>
{
    public void Configure(EntityTypeBuilder<UserRow> builder)
    {
        builder.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDUser");
        builder.Property(row => row.RoleId).HasColumnName("IDRole");
        builder.Property(row => row.Email).HasColumnName("Email");
        builder.Property(row => row.FullName).HasColumnName("FullName");
        builder.Property(row => row.Phone).HasColumnName("Phone");
        builder.Property(row => row.IsActive).HasColumnName("IsActive");
        builder.Property(row => row.LockedUntil).HasColumnName("LockedUntil");
        builder.Property(row => row.CreatedAt).HasColumnName("CreatedAt");
        builder.Property(row => row.IsGuest).HasColumnName("IsGuest");
    }
}

internal sealed class RoleRowConfiguration : IEntityTypeConfiguration<RoleRow>
{
    public void Configure(EntityTypeBuilder<RoleRow> builder)
    {
        builder.ToTable("Roles", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDRole");
        builder.Property(row => row.Name).HasColumnName("Name");
    }
}
