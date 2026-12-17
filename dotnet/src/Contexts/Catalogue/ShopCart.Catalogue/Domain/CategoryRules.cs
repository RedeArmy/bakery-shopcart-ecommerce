using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Domain;

/// <summary>Lo que el administrador escribe de una categoría.</summary>
public sealed record CategoryDetails(string Name, string? Description, int? ParentId);

/// <summary>Las reglas que antes vivían en <c>SP_Categories_*</c>, con sus mismos códigos de error.</summary>
public static class CategoryRules
{
    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can manage the catalogue.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Category not found.");
    public static readonly DomainError ParentNotFound = new("NOT_FOUND", "Parent category not found.");
    public static readonly DomainError NameInUse = new("CONFLICT", "A category with that name already exists.");
    public static readonly DomainError CircularHierarchy = new("BUSINESS_RULE_VIOLATION", "A category cannot be its own ancestor.");
    public static readonly DomainError StillInUse = new("BUSINESS_RULE_VIOLATION", "The category still has active products or subcategories.");

    /// <summary>
    /// Un padre que sea la propia categoría o una de sus descendientes cerraría un ciclo y el árbol dejaría de tener raíz.
    /// <paramref name="parents"/> dice de quién cuelga cada categoría.
    /// </summary>
    public static bool ClosesCycle(int category, int newParent, IReadOnlyDictionary<int, int?> parents)
    {
        var visited = new HashSet<int>();
        for (int? current = newParent; current is { } ancestor && visited.Add(ancestor); current = parents.GetValueOrDefault(ancestor))
        {
            if (ancestor == category)
            {
                return true;
            }
        }

        return false;
    }
}
