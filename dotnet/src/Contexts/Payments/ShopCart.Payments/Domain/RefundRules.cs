using ShopCart.SharedKernel;

namespace ShopCart.Payments.Domain;

/// <summary>Las reglas que antes vivían en <c>SP_Refunds_Mark</c>, con sus mismos códigos de error.</summary>
public static class RefundRules
{
    public const string Processed = "Processed";
    public const string Failed = "Failed";

    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can mark a refund.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Refund not found.");
    public static readonly DomainError AlreadyProcessed = new("BUSINESS_RULE_VIOLATION", "A processed refund cannot change.");

    /// <summary>Sin la referencia no se puede demostrar adónde fue el dinero.</summary>
    public static readonly DomainError ReferenceRequired = new("INVALID_PARAMETER", "A processed refund needs the ExternalReference of the transfer.");
}
