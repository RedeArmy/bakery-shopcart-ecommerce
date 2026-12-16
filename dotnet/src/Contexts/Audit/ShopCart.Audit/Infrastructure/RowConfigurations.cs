using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Audit.Infrastructure;

internal sealed class AuditLogRowConfiguration : IEntityTypeConfiguration<AuditLogRow>
{
    public void Configure(EntityTypeBuilder<AuditLogRow> builder)
    {
        builder.ToTable("AuditLog", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDAuditLog");
        builder.Property(row => row.Module).HasColumnName("Module");
        builder.Property(row => row.EntityName).HasColumnName("EntityName");
        builder.Property(row => row.EntityKey).HasColumnName("EntityKey");
        builder.Property(row => row.Action).HasColumnName("Action");
        builder.Property(row => row.PreviousValue).HasColumnName("PreviousValue");
        builder.Property(row => row.NewValue).HasColumnName("NewValue");
        builder.Property(row => row.UserId).HasColumnName("IDUser");
        builder.Property(row => row.CreatedAt).HasColumnName("CreatedAt");
    }
}

internal sealed class AuthorRowConfiguration : IEntityTypeConfiguration<AuthorRow>
{
    public void Configure(EntityTypeBuilder<AuthorRow> builder)
    {
        builder.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDUser");
        builder.Property(row => row.FullName).HasColumnName("FullName");
    }
}
