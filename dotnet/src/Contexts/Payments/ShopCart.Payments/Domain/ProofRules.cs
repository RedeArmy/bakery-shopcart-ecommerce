using System.Text.RegularExpressions;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

/// <summary>Qué se admite como comprobante y con qué nombre se muestra (ADR-0018).</summary>
internal static partial class ProofRules
{
    private const int MaxName = 255;
    private const string Fallback = "proof";

    public static readonly DomainError UnsupportedType = new("UNSUPPORTED_FILE_TYPE", "The file must be a JPEG, a PNG or a PDF");
    public static readonly DomainError NoPendingDeposit = new("NO_PENDING_DEPOSIT", "The order has no deposit waiting for a proof");
    public static readonly DomainError OrderNotFound = new("NOT_FOUND", "Order not found.");
    public static readonly DomainError PaymentNotFound = new("NOT_FOUND", "Payment not found.");
    public static readonly DomainError BankAccountNotFound = new("NOT_FOUND", "Bank account not found.");
    public static readonly DomainError BankAccountRequired = new("BANK_ACCOUNT_REQUIRED", "Say which bank account received the deposit.");
    public static readonly DomainError DateOutOfRange = new("DEPOSIT_DATE_INVALID", "The deposit date must be between the day of the order and today.");
    public static readonly DomainError InvalidAmount = new("INVALID_PARAMETER", "The deposited amount must be above zero.");
    public static readonly DomainError NotPending = new("BUSINESS_RULE_VIOLATION", "A proof can only be registered for a pending deposit.");
    public static readonly DomainError AttemptsExceeded = new("DEPOSIT_ATTEMPTS_EXCEEDED", "The maximum number of deposit attempts was reached.");
    public static readonly DomainError ReferenceUsed = new("REFERENCE_ALREADY_USED", "The bank reference backs another payment.");
    public static readonly DomainError FileReused = new("PAYMENT_PROOF_REUSED", "The file already backs another payment.");
    public static readonly DomainError NotAwaitingPayment = new("BUSINESS_RULE_VIOLATION", "Only an order pending payment admits another deposit attempt.");
    public static readonly DomainError AttemptOpen = new("BUSINESS_RULE_VIOLATION", "The order already has an open payment attempt.");
    public static readonly DomainError ReservationExpired = new("RESERVATION_EXPIRED", "The reservation of the order is no longer valid.");
    public static readonly DomainError KeyInUse = new("IDEMPOTENCY_KEY_IN_USE", "The key was already used for another payment.");

    // Los días son de Guatemala: UTC-6, sin horario de verano
    public static DateOnly LocalDay(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(-6));

    // Ni la extensión ni el Content-Type que declara el cliente cuentan: son lo primero que se falsea
    public static string? MimeTypeOf(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        return content.StartsWith("%PDF-"u8) ? "application/pdf" : null;
    }

    [GeneratedRegex(@"[^A-Za-z0-9_.\- ]")]
    private static partial Regex Unsafe();

    /// <summary>Quita lo que no sea seguro en una cabecera <c>Content-Disposition</c>; el nombre del cliente solo se muestra, no se usa en disco.</summary>
    public static string SafeFileName(string name)
    {
        var last = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
        var cleaned = Unsafe().Replace(last, "_").TrimStart('.').Trim();
        return cleaned.Length == 0 ? Fallback : cleaned[..Math.Min(cleaned.Length, MaxName)];
    }
}
