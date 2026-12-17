using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Domain;

/// <summary>Un atributo de una variante, como «Tamaño: Grande».</summary>
public sealed record VariantAttributeValue(string Name, string Value);

/// <summary>Las reglas que antes vivían en <c>SP_Variants_*</c>, con sus mismos códigos de error.</summary>
public static class VariantRules
{
    public static readonly DomainError NotFound = new("NOT_FOUND", "Variant not found.");
    public static readonly DomainError ProductNotFound = new("NOT_FOUND", "Product not found.");
    public static readonly DomainError PriceNotPositive = new("INVALID_PARAMETER", "The price must be greater than zero.");
    public static readonly DomainError RepeatedAttribute = new("INVALID_PARAMETER", "An attribute name cannot be repeated.");
    public static readonly DomainError SkuInUse = new("CONFLICT", "A variant with that SKU already exists.");
    public static readonly DomainError InactiveProduct = new("BUSINESS_RULE_VIOLATION", "A variant cannot be added to an inactive product.");
    public static readonly DomainError CannotActivate = new("BUSINESS_RULE_VIOLATION", "A variant of an inactive product cannot be activated.");
    public static readonly DomainError WrongStockVariant = new("BUSINESS_RULE_VIOLATION", "The stock variant must be a variant of the same product that holds its own stock.");

    /// <summary>Los nombres se comparan como la columna: sin distinguir mayúsculas.</summary>
    public static bool RepeatsAName(IReadOnlyList<VariantAttributeValue> attributes) =>
        attributes.Select(attribute => attribute.Name).Distinct(StringComparer.InvariantCultureIgnoreCase).Count() < attributes.Count;
}
