using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Lo que el cliente escribe de una dirección de entrega.</summary>
public sealed record AddressDetails(
    string Label,
    string Recipient,
    string Phone,
    string Line1,
    string? Line2,
    string Municipality,
    string Department,
    string? Reference,
    bool IsActive);

/// <summary>Las reglas que antes vivían en <c>SP_Addresses_Save</c>, con sus mismos códigos de error.</summary>
public static class AddressRules
{
    /// <summary>Una dirección de otra persona y una que no existe responden igual: no hay nada que adivinar por el identificador.</summary>
    public static readonly DomainError NotFound = new("NOT_FOUND", "Address not found.");

    public static readonly DomainError CreatedInactive = new("INVALID_PARAMETER", "A new address cannot be created inactive.");
}
