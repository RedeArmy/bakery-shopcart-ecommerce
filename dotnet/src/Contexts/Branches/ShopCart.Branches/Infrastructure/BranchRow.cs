using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Branches.Infrastructure;

internal sealed class BranchRow
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Line1 { get; set; } = string.Empty;

    public string Municipality { get; set; } = string.Empty;

    public string Department { get; set; } = string.Empty;

    public string? Phone { get; set; }

    public string? OpeningHours { get; set; }

    public bool IsActive { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

internal sealed class BranchRowConfiguration : IEntityTypeConfiguration<BranchRow>
{
    public void Configure(EntityTypeBuilder<BranchRow> builder)
    {
        builder.ToTable("Branches", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(branch => branch.Id);
        builder.Property(branch => branch.Id).HasColumnName("IDBranch");
        builder.Property(branch => branch.Name).HasColumnName("Name");
        builder.Property(branch => branch.Line1).HasColumnName("Line1");
        builder.Property(branch => branch.Municipality).HasColumnName("Municipality");
        builder.Property(branch => branch.Department).HasColumnName("Department");
        builder.Property(branch => branch.Phone).HasColumnName("Phone");
        builder.Property(branch => branch.OpeningHours).HasColumnName("OpeningHours");
        builder.Property(branch => branch.IsActive).HasColumnName("IsActive");
        builder.Property(branch => branch.UpdatedAt).HasColumnName("UpdatedAt").HasPrecision(3);
    }
}
