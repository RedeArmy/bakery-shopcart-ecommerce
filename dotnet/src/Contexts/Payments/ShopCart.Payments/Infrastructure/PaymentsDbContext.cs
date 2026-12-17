using Microsoft.EntityFrameworkCore;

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

/// <summary>Una entrada de la bitácora. Solo se inserta: la cuenta de la aplicación no puede cambiarlas ni borrarlas.</summary>
internal sealed class AuditRow
{
    public long Id { get; set; }

    public string Module { get; set; } = string.Empty;

    public string EntityName { get; set; } = string.Empty;

    public string EntityKey { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string? PreviousValue { get; set; }

    public string? NewValue { get; set; }

    public int? UserId { get; set; }
}

/// <summary>Las columnas de una cuenta que dicen si puede administrar; aquí no se lee nada más de ella.</summary>
internal sealed class ActorRow
{
    public int Id { get; set; }

    public byte RoleId { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>
/// Las tablas del contexto. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo
/// puede escribir lo que V0025 le concede: métodos de pago y entradas nuevas de la bitácora.
/// </summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<PaymentMethodRow> PaymentMethods => Set<PaymentMethodRow>();

    public DbSet<AuditRow> Audit => Set<AuditRow>();

    public DbSet<ActorRow> Actors => Set<ActorRow>();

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
        modelBuilder.Entity<AuditRow>(entry =>
        {
            entry.ToTable("AuditLog", "dbo");
            entry.HasKey(row => row.Id);
            entry.Property(row => row.Id).HasColumnName("IDAuditLog").ValueGeneratedOnAdd();
            entry.Property(row => row.UserId).HasColumnName("IDUser");
        });
        modelBuilder.Entity<ActorRow>(actor =>
        {
            actor.ToTable("Users", "dbo");
            actor.HasKey(row => row.Id);
            actor.Property(row => row.Id).HasColumnName("IDUser");
            actor.Property(row => row.RoleId).HasColumnName("IDRole");
        });
    }
}
