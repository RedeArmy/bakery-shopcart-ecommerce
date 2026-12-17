using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

/// <summary>Lo que el administrador escribe de una cuenta donde los clientes depositan.</summary>
public sealed record BankAccountDetails(string BankName, string AccountType, string AccountNumber, string HolderName, string? Instructions, bool IsActive);

/// <summary>Las reglas que antes vivían en <c>SP_BankAccounts_Save</c>, con sus mismos códigos de error.</summary>
public static class BankAccountRules
{
    public const string Checking = "Checking";
    public const string Savings = "Savings";

    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can save a bank account.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Bank account not found.");
    public static readonly DomainError AlreadyRegistered = new("CONFLICT", "The bank account is already registered.");
}
