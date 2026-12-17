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

/// <summary>Una cuenta donde los clientes depositan (<c>dbo.BankAccounts</c>).</summary>
internal sealed class BankAccountRow
{
    public int Id { get; set; }

    public string BankName { get; set; } = string.Empty;

    public string AccountType { get; set; } = string.Empty;

    public string AccountNumber { get; set; } = string.Empty;

    public string HolderName { get; set; } = string.Empty;

    // La pone la base (siempre GTQ): nula en una fila nueva para que EF no la envíe
    public string Currency { get; set; } = null!;

    public string? Instructions { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>
/// Las tablas del contexto. El esquema lo crean los scripts V* (no hay migraciones de EF, ADR-0032) y la cuenta de la aplicación solo
/// puede escribir lo que V0025 y V0029 le conceden: métodos de pago, cuentas bancarias y entradas nuevas de la bitácora.
/// </summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<PaymentMethodRow> PaymentMethods => Set<PaymentMethodRow>();

    public DbSet<BankAccountRow> BankAccounts => Set<BankAccountRow>();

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
        modelBuilder.Entity<BankAccountRow>(account =>
        {
            account.ToTable("BankAccounts", "dbo");
            account.HasKey(row => row.Id);
            account.Property(row => row.Id).HasColumnName("IDBankAccount").ValueGeneratedOnAdd();
            account.Property(row => row.BankName).HasMaxLength(80);
            account.Property(row => row.AccountType).HasMaxLength(12);
            account.Property(row => row.AccountNumber).HasMaxLength(30);
            account.Property(row => row.HolderName).HasMaxLength(120);
            account.Property(row => row.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).ValueGeneratedOnAdd();
            account.Property(row => row.Instructions).HasMaxLength(300);
        });
        modelBuilder.MapAuditedWrites();
    }
}
