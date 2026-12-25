namespace ShopCart.Payments.Features;

/// <summary>Una cuenta tal como la publica el contrato (<c>BankAccount</c> en openapi.yaml).</summary>
public sealed record BankAccountResponse(
    int IdBankAccount,
    string BankName,
    string AccountType,
    string AccountNumber,
    string HolderName,
    string Currency,
    string? Instructions,
    bool IsActive);
