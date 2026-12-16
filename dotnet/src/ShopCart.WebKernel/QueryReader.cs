using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace ShopCart.WebKernel;

/// <summary>
/// Lee valores de la cadena de consulta con las mismas reglas que el backend Express (Zod). Cada lectura anota su error en la lista
/// que recibe y devuelve el valor por defecto, para que el endpoint recoja todos los errores a la vez, como hace él.
/// </summary>
public static partial class QueryReader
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

    /// <summary>
    /// Un instante ISO 8601 con zona, como el <c>z.iso.datetime({ offset: true })</c> de Express: segundos obligatorios y la zona es «Z» o ±HH:MM.
    /// Se devuelve en UTC y con milisegundos, que es lo que guardan las columnas DATETIME2(3); nulo si no viene.
    /// </summary>
    public static DateTime? Instant(IQueryCollection query, string name, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return null;
        }

        var text = raw.ToString();
        if (IsoInstant().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            var utc = value.UtcDateTime;
            return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        }

        issues.Add(new ValidationIssue(name, "Expected an ISO 8601 date and time with its zone, such as 2026-03-01T10:00:00Z"));
        return null;
    }

    /// <summary>Un día <c>yyyy-MM-dd</c> del calendario, como el <c>z.iso.date()</c> de Express; nulo si no viene.</summary>
    public static DateOnly? Day(IQueryCollection query, string name, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return null;
        }

        if (IsoDay().IsMatch(raw.ToString())
            && DateOnly.TryParseExact(raw.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day;
        }

        issues.Add(new ValidationIssue(name, "Expected an ISO 8601 date, such as 2026-03-01"));
        return null;
    }

    /// <summary>Una de las opciones permitidas, como el <c>z.enum</c> de Express; si falta, <paramref name="fallback"/>.</summary>
    public static string Choice(IQueryCollection query, string name, IReadOnlyList<string> allowed, string fallback, List<ValidationIssue> issues)
    {
        if (!query.TryGetValue(name, out var raw))
        {
            return fallback;
        }

        var text = raw.ToString();
        if (allowed.Contains(text, StringComparer.Ordinal))
        {
            return text;
        }

        issues.Add(new ValidationIssue(name, $"Expected one of: {string.Join(", ", allowed)}"));
        return fallback;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IsoDay();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IsoInstant();
}
