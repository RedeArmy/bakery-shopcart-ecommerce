using Microsoft.EntityFrameworkCore;

namespace ShopCart.Payments.Infrastructure;

internal sealed class PaymentRow
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public byte MethodId { get; init; }

    public byte StatusId { get; init; }

    public decimal Amount { get; init; }

    public DateTime ExpiresAt { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime? ResolvedAt { get; init; }
}

internal sealed class MethodRow
{
    public byte Id { get; init; }

    public string Code { get; init; } = string.Empty;

    public string Kind { get; init; } = string.Empty;
}

internal sealed class PaymentStatusRow
{
    public byte Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class DepositRow
{
    public int PaymentId { get; init; }

    public int? BankAccountId { get; init; }

    public string? ReferenceNumber { get; init; }

    public DateOnly? DepositDate { get; init; }

    public decimal? DepositedAmount { get; init; }

    public bool IsCurrent { get; init; }

    public string? RejectionReason { get; init; }

    public DateTime? ReviewedAt { get; init; }
}

internal sealed class ProofRow
{
    public int Id { get; init; }

    public int PaymentId { get; init; }

    public string OriginalFileName { get; init; } = string.Empty;

    public string MimeType { get; init; } = string.Empty;

    public string StorageKey { get; init; } = string.Empty;

    public int SizeBytes { get; init; }

    public DateTime UploadedAt { get; init; }
}

internal sealed class RefundRow
{
    public int Id { get; init; }

    public int PaymentId { get; init; }

    public int? ReturnId { get; init; }

    public decimal Amount { get; init; }

    public string Reason { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public string? ExternalReference { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime? ProcessedAt { get; init; }
}

/// <summary>De un pedido solo lo que un pago muestra de él.</summary>
internal sealed class PaidOrderRow
{
    public int Id { get; init; }

    public string OrderNumber { get; init; } = string.Empty;

    public int UserId { get; init; }

    public string? PickupBranchName { get; init; }

    public DateOnly RequestedDeliveryDate { get; init; }
}

internal sealed class PayerRow
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;
}

internal sealed class SettingRow
{
    public string Key { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;
}

/// <summary>
/// Lectura de los pagos. Solo describe las columnas que el rol de lectura tiene concedidas (V0062 y anteriores); las escrituras de los
/// depósitos, el efectivo y los reembolsos no pasan por aquí.
/// </summary>
internal sealed class PaymentReadsDbContext(DbContextOptions<PaymentReadsDbContext> options) : DbContext(options)
{
    public DbSet<PaymentRow> Payments => Set<PaymentRow>();

    public DbSet<MethodRow> Methods => Set<MethodRow>();

    public DbSet<PaymentStatusRow> Statuses => Set<PaymentStatusRow>();

    public DbSet<DepositRow> Deposits => Set<DepositRow>();

    public DbSet<ProofRow> Proofs => Set<ProofRow>();

    public DbSet<RefundRow> Refunds => Set<RefundRow>();

    public DbSet<BankAccountRow> BankAccounts => Set<BankAccountRow>();

    public DbSet<PaidOrderRow> Orders => Set<PaidOrderRow>();

    public DbSet<PayerRow> Users => Set<PayerRow>();

    public DbSet<SettingRow> Settings => Set<SettingRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PaymentRow>(payment =>
        {
            payment.ToTable("Payments", "dbo", table => table.ExcludeFromMigrations());
            payment.HasKey(row => row.Id);
            payment.Property(row => row.Id).HasColumnName("IDPayment");
            payment.Property(row => row.OrderId).HasColumnName("IDOrder");
            payment.Property(row => row.MethodId).HasColumnName("IDPaymentMethod");
            payment.Property(row => row.StatusId).HasColumnName("IDPaymentStatus");
        });
        modelBuilder.Entity<MethodRow>(method =>
        {
            method.ToTable("PaymentMethods", "dbo", table => table.ExcludeFromMigrations());
            method.HasKey(row => row.Id);
            method.Property(row => row.Id).HasColumnName("IDPaymentMethod");
        });
        modelBuilder.Entity<PaymentStatusRow>(status =>
        {
            status.ToTable("PaymentStatuses", "dbo", table => table.ExcludeFromMigrations());
            status.HasKey(row => row.Id);
            status.Property(row => row.Id).HasColumnName("IDPaymentStatus");
        });
        modelBuilder.Entity<DepositRow>(deposit =>
        {
            deposit.ToTable("PaymentDeposits", "dbo", table => table.ExcludeFromMigrations());
            deposit.HasKey(row => row.PaymentId);
            deposit.Property(row => row.PaymentId).HasColumnName("IDPayment");
            deposit.Property(row => row.BankAccountId).HasColumnName("IDBankAccount");
        });
        modelBuilder.Entity<ProofRow>(proof =>
        {
            proof.ToTable("PaymentProofs", "dbo", table => table.ExcludeFromMigrations());
            proof.HasKey(row => row.Id);
            proof.Property(row => row.Id).HasColumnName("IDPaymentProof");
            proof.Property(row => row.PaymentId).HasColumnName("IDPayment");
        });
        modelBuilder.Entity<RefundRow>(refund =>
        {
            refund.ToTable("Refunds", "dbo", table => table.ExcludeFromMigrations());
            refund.HasKey(row => row.Id);
            refund.Property(row => row.Id).HasColumnName("IDRefund");
            refund.Property(row => row.PaymentId).HasColumnName("IDPayment");
            refund.Property(row => row.ReturnId).HasColumnName("IDReturn");
        });
        modelBuilder.Entity<BankAccountRow>(account =>
        {
            account.ToTable("BankAccounts", "dbo", table => table.ExcludeFromMigrations());
            account.HasKey(row => row.Id);
            account.Property(row => row.Id).HasColumnName("IDBankAccount");
        });
        modelBuilder.Entity<PaidOrderRow>(order =>
        {
            order.ToTable("Orders", "dbo", table => table.ExcludeFromMigrations());
            order.HasKey(row => row.Id);
            order.Property(row => row.Id).HasColumnName("IDOrder");
            order.Property(row => row.UserId).HasColumnName("IDUser");
        });
        modelBuilder.Entity<PayerRow>(user =>
        {
            user.ToTable("Users", "dbo", table => table.ExcludeFromMigrations());
            user.HasKey(row => row.Id);
            user.Property(row => row.Id).HasColumnName("IDUser");
        });
        modelBuilder.Entity<SettingRow>(setting =>
        {
            setting.ToTable("Configuration", "dbo", table => table.ExcludeFromMigrations());
            setting.HasKey(row => row.Key);
            setting.Property(row => row.Key).HasColumnName("SettingKey");
            setting.Property(row => row.Value).HasColumnName("SettingValue");
        });
    }
}
