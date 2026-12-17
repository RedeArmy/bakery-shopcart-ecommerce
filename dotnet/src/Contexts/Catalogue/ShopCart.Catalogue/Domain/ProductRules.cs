using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Domain;

/// <summary>Lo que el administrador escribe de un producto; sus variantes y su precio se escriben aparte.</summary>
public sealed record ProductDetails(int CategoryId, string Name, string? Description, byte LeadTimeDays);

/// <summary>Las reglas que antes vivían en <c>SP_Products_*</c>, con sus mismos códigos de error.</summary>
public static class ProductRules
{
    public static readonly DomainError NotFound = new("NOT_FOUND", "Product not found.");
    public static readonly DomainError CategoryNotFound = new("NOT_FOUND", "Category not found.");
    public static readonly DomainError ModifiedBySomeoneElse = new("CONFLICT", "The product was modified by someone else.");
}
