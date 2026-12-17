using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Un método de pago (<c>dbo.PaymentMethods</c>). El identificador no es automático: los códigos viejos son fijos.</summary>
internal sealed class PaymentMethodRow
{
    public byte Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string? Title { get; set; }

    public string? Description { get; set; }

    public bool AppliesToDelivery { get; set; }

    public bool AppliesToPickup { get; set; }

    public bool IsActive { get; set; }

    public DateTime? UpdatedAt { get; set; }
}

/// <summary>
/// Las tablas del contexto. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo
/// puede escribir lo que V0025 le concede: métodos de pago y entradas nuevas de la bitácora.
/// </summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<PaymentMethodRow> PaymentMethods => Set<PaymentMethodRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PaymentMethodRow>(method =>
        {
            method.ToTable("PaymentMethods", "dbo");
            method.HasKey(row => row.Id);
            method.Property(row => row.Id).HasColumnName("IDPaymentMethod").ValueGeneratedNever();
            method.Property(row => row.Code).HasMaxLength(30);
            method.Property(row => row.Name).HasMaxLength(60);
            method.Property(row => row.Kind).HasMaxLength(10);
            method.Property(row => row.Title).HasMaxLength(80);
            method.Property(row => row.Description).HasMaxLength(300);
            method.Property(row => row.UpdatedAt).HasPrecision(3);
        });
        modelBuilder.MapAuditedWrites();
    }
}
