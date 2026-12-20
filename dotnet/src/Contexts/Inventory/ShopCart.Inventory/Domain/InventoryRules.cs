using ShopCart.SharedKernel;

namespace ShopCart.Inventory.Domain;

/// <summary>Las reglas que antes vivían en <c>SP_Inventory_*</c>, con sus mismos códigos y textos de error.</summary>
public static class InventoryRules
{
    public static readonly DomainError NotFound = new("NOT_FOUND", "Variant not found.");
    public static readonly DomainError NotStaff = new("BUSINESS_RULE_VIOLATION", "Only an active operator or administrator can change the stock.");
    public static readonly DomainError BelowReserved = new("BUSINESS_RULE_VIOLATION", "The stock cannot be set below the reserved units.");
    public static readonly DomainError TooMuchStock = new("BUSINESS_RULE_VIOLATION", "The stock would exceed the maximum that can be stored.");
    public static readonly DomainError EmptyRange = new("INVALID_PARAMETER", "From must be before To.");
}

/// <summary>Los tipos de movimiento que escribe el personal (semilla S0004).</summary>
public static class MovementTypes
{
    public const byte Entry = 1;
    public const byte Adjustment = 3;
}
