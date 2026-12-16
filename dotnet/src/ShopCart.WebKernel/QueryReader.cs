using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace ShopCart.WebKernel;

/// <summary>
/// Lee valores de la cadena de consulta con las mismas reglas que el backend Express (Zod). Cada lectura anota su error en la lista
/// que recibe y devuelve el valor por defecto, para que el endpoint recoja todos los errores a la vez, como hace él.
/// </summary>
public static class QueryReader
{
    /// <summary>Un entero entre <paramref name="minimum"/> y <paramref name="maximum"/>; si falta, <paramref name="fallback"/>.</summary>
    public static int Whole(IQueryCollection query, string name, int fallback, int minimum, int maximum, List<ValidationIssue> issues)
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

    /// <summary>Un indicador que solo admite <c>true</c> o <c>false</c>; nulo si no viene.</summary>
    public static bool? Flag(IQueryCollection query, string name, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return null;
        }

        switch (raw.ToString())
        {
            case "true":
                return true;
            case "false":
                return false;
            default:
                issues.Add(new ValidationIssue(name, "Expected true or false"));
                return null;
        }
    }

    /// <summary>La página y el tamaño del listado paginado del contrato: página desde 1 y tamaño de 1 a 100, 20 por defecto.</summary>
    public static (int Page, int Size) Paging(IQueryCollection query, List<ValidationIssue> issues) =>
        (Whole(query, "page", 1, 1, int.MaxValue, issues), Whole(query, "size", 20, 1, 100, issues));

    /// <summary>Un texto sin espacios sobrantes con un largo máximo; nulo si no viene o quedó vacío.</summary>
    public static string? Text(IQueryCollection query, string name, int maxLength, List<ValidationIssue> issues)
    {
        var text = query[name].ToString().Trim();
        if (text.Length > maxLength)
        {
            issues.Add(new ValidationIssue(name, $"The text must have at most {maxLength} characters"));
        }

        return text.Length == 0 ? null : text;
    }
}
