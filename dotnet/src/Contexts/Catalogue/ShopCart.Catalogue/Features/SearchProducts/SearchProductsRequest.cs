using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using ShopCart.WebKernel;

namespace ShopCart.Catalogue.Features.SearchProducts;

/// <summary>
/// Lee la cadena de consulta con las mismas reglas que el backend Express (Zod): página desde 1, tamaño de 1 a 100, importes con dos
/// decimales, orden entre cuatro valores. Recoge todos los errores a la vez, como él.
/// </summary>
internal static partial class SearchProductsRequest
{
    private const int MaxTextLength = 100;

    public static (SearchProductsQuery? Query, IReadOnlyList<ValidationIssue> Issues) Read(IQueryCollection query)
    {
        var issues = new List<ValidationIssue>();

        var page = Integer(query, "page", 1, 1, int.MaxValue, issues);
        var size = Integer(query, "size", 20, 1, 100, issues);
        var text = query["q"].ToString().Trim();
        if (text.Length > MaxTextLength)
        {
            issues.Add(new ValidationIssue("q", $"The text must have at most {MaxTextLength} characters"));
        }

        int? categoryId = null;
        if (query.TryGetValue("category", out var rawCategory))
        {
            var category = Integer(query, "category", 0, 1, int.MaxValue, issues);
            categoryId = rawCategory.Count > 0 ? category : null;
        }

        var min = Money(query, "min", issues);
        var max = Money(query, "max", issues);
        var inStockOnly = Flag(query, "available", issues);
        var sort = Sort(query, issues);

        if (issues.Count > 0)
        {
            return (null, issues);
        }

        return (new SearchProductsQuery(text.Length == 0 ? null : text, categoryId, min, max, inStockOnly, sort, page, size), issues);
    }

    private static int Integer(IQueryCollection query, string name, int fallback, int minimum, int maximum, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return fallback;
        }

        if (int.TryParse(raw.ToString().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value) && value >= minimum && value <= maximum)
        {
            return value;
        }

        issues.Add(new ValidationIssue(name, maximum == int.MaxValue
            ? $"{name} must be an integer of at least {minimum}"
            : $"{name} must be an integer between {minimum} and {maximum}"));
        return fallback;
    }

    private static decimal? Money(IQueryCollection query, string name, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return null;
        }

        // Importes de la API: texto decimal con exactamente dos decimales (ADR-0020), no un número cualquiera
        if (MoneyText().IsMatch(raw.ToString()) && decimal.TryParse(raw.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return value;
        }

        issues.Add(new ValidationIssue(name, "Amounts are decimal strings such as \"145.00\""));
        return null;
    }

    private static bool Flag(IQueryCollection query, string name, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return false;
        }

        switch (raw.ToString())
        {
            case "true":
                return true;
            case "false":
                return false;
            default:
                issues.Add(new ValidationIssue(name, "Expected true or false"));
                return false;
        }
    }

    private static ProductSort Sort(IQueryCollection query, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue("sort", out var raw))
        {
            return ProductSort.Name;
        }

        switch (raw.ToString())
        {
            case "name":
                return ProductSort.Name;
            case "price_asc":
                return ProductSort.PriceAscending;
            case "price_desc":
                return ProductSort.PriceDescending;
            case "newest":
                return ProductSort.Newest;
            default:
                issues.Add(new ValidationIssue("sort", "sort must be name, price_asc, price_desc or newest"));
                return ProductSort.Name;
        }
    }

    [GeneratedRegex(@"^\d{1,16}\.\d{2}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MoneyText();
}
