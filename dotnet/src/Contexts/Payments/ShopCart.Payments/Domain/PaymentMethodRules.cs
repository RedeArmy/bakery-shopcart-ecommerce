using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

public static class PaymentKinds
{
    public const string Card = "Card";
    public const string Deposit = "Deposit";
    public const string Cash = "Cash";
}

/// <summary>Lo que el administrador escribe de un método de pago.</summary>
public sealed record PaymentMethodDetails(string Title, string? Description, bool AppliesToDelivery, bool AppliesToPickup);

/// <summary>Las reglas que antes vivían en <c>SP_PaymentMethods_*</c>, con sus mismos códigos de error.</summary>
public static class PaymentMethodRules
{
    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can manage the payment methods.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Payment method not found.");
    public static readonly DomainError NotManaged = new("PAYMENT_METHOD_NOT_MANAGED", "The card payment is configured with the provider, not here.");
    public static readonly DomainError TitleInUse = new("PAYMENT_METHOD_TITLE_IN_USE", "An active payment method with that title already exists.");
    public static readonly DomainError NoFreeIdentifier = new("BUSINESS_RULE_VIOLATION", "There are no free payment method identifiers left.");
    public static readonly DomainError AppliesToNothing = new("INVALID_PARAMETER", "The method must apply to a delivery, a pickup or both.");

    /// <summary>El efectivo se cobra en la sucursal: se guarda solo para recogidas, se pida lo que se pida.</summary>
    public static Result<PaymentMethodDetails> Normalise(string kind, PaymentMethodDetails details)
    {
        var normalised = kind == PaymentKinds.Cash ? details with { AppliesToDelivery = false, AppliesToPickup = true } : details;
        return normalised.AppliesToDelivery || normalised.AppliesToPickup
            ? Result.Success(normalised)
            : Result.Failure<PaymentMethodDetails>(AppliesToNothing);
    }
}
