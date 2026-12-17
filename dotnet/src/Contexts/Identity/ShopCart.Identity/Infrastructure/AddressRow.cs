using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Una dirección del cliente (<c>dbo.Addresses</c>). Se retira desactivándola, nunca se borra.</summary>
internal sealed class AddressRow
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public string Label { get; set; } = string.Empty;

    public string Recipient { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public string Line1 { get; set; } = string.Empty;

    public string? Line2 { get; set; }

    public string Municipality { get; set; } = string.Empty;

    public string Department { get; set; } = string.Empty;

    public string? Reference { get; set; }

    public bool IsActive { get; set; }
}

internal sealed class AddressRowConfiguration : IEntityTypeConfiguration<AddressRow>
{
    public void Configure(EntityTypeBuilder<AddressRow> builder)
    {
        builder.ToTable("Addresses", "dbo", table => table.ExcludeFromMigrations());
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("IDAddress").ValueGeneratedOnAdd();
        builder.Property(row => row.UserId).HasColumnName("IDUser");
        builder.Property(row => row.Label).HasMaxLength(40);
        builder.Property(row => row.Recipient).HasMaxLength(120);
        builder.Property(row => row.Phone).HasMaxLength(20);
        builder.Property(row => row.Line1).HasMaxLength(200);
        builder.Property(row => row.Line2).HasMaxLength(200);
        builder.Property(row => row.Municipality).HasMaxLength(80);
        builder.Property(row => row.Department).HasMaxLength(80);
        builder.Property(row => row.Reference).HasMaxLength(200);
    }
}
