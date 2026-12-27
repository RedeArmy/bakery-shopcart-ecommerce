using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

/// <summary>Lo que el administrador escribe de una cuenta donde los clientes depositan.</summary>
public sealed record BankAccountDetails(string BankName, string AccountType, string AccountNumber, string HolderName, string? Instructions, bool IsActive);

/// <summary>Las reglas que antes vivían en <c>SP_BankAccounts_Save</c>, con sus mismos códigos de error.</summary>
public static class BankAccountRules
{
    public const string Checking = "Checking";
    public const string Savings = "Savings";

    // Los bancos de la Cámara de Compensación Bancaria del Banco de Guatemala. La pantalla ofrece la misma lista (banks.ts) y una
    // prueba compara las dos
    // cspell:disable
    public static readonly IReadOnlySet<string> Banks = new HashSet<string>(StringComparer.Ordinal)
    {
        "BAC (Banco de América Central)",
        "Banco Agromercantil (BAM)",
        "Banco Azteca",
        "Banco Credicorp",
        "Banco Cuscatlán",
        "Banco de Antigua",
        "Banco de Desarrollo Rural (Banrural)",
        "Banco de los Trabajadores (Bantrab)",
        "Banco Ficohsa",
        "Banco G&T Continental",
        "Banco Industrial",
        "Banco Internacional",
        "Banco INV",
        "Banco Multimoney",
        "Banco Nexa",
        "Banco Promerica",
        "Citibank",
        "Crédito Hipotecario Nacional (CHN)",
        "Vivibanco",
    };
    // cspell:enable

    public static readonly DomainError UnknownBank = new("UNKNOWN_BANK", "Choose a bank from the list.");
    public static readonly DomainError RemovedBefore = new("BANK_ACCOUNT_REMOVED", "The bank account is registered but removed; reactivate it.");
    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can save a bank account.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Bank account not found.");
    public static readonly DomainError AlreadyRegistered = new("CONFLICT", "The bank account is already registered.");
}
