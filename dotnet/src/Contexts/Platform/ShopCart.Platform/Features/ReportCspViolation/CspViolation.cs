using System.Text;
using System.Text.Json.Nodes;

namespace ShopCart.Platform.Features.ReportCspViolation;

/// <summary>Lo que se registra de una infracción de la política de contenido: solo campos conocidos y ya saneados.</summary>
internal sealed record CspViolation(string Directive, string Blocked, string Document, string Disposition, string Source);

/// <summary>
/// Lee los dos formatos con los que un navegador informa de una infracción de la Content-Security-Policy: el de <c>report-uri</c>
/// (<c>application/csp-report</c>, un objeto <c>{"csp-report": {...}}</c> con claves en kebab-case) y el de la API de Reporting
/// (<c>application/reports+json</c>, una lista de <c>{type, body}</c> con claves en camelCase). El cuerpo lo escribe cualquiera que llegue al
/// borde, así que de él solo se toman campos conocidos, sin la consulta ni el fragmento de las direcciones, sin caracteres de control y
/// con un largo máximo: lo que acaba en el registro no puede falsificar líneas ni arrastrar un token que viajara en una dirección.
/// </summary>
internal static class CspViolations
{
    /// <summary>Más informes que esos en una misma solicitud no aportan nada y son una forma barata de llenar el registro.</summary>
    public const int MaxPerRequest = 10;

    private const int MaxLength = 200;

    public static IReadOnlyList<CspViolation> Read(JsonNode? root)
    {
        var found = new List<CspViolation>();
        foreach (var candidate in Candidates(root))
        {
            if (found.Count == MaxPerRequest)
            {
                break;
            }

            found.Add(new CspViolation(
                Directive(Text(candidate, "effective-directive", "effectiveDirective") ?? Text(candidate, "violated-directive", "violatedDirective")),
                Address(Text(candidate, "blocked-uri", "blockedURL")),
                Address(Text(candidate, "document-uri", "documentURL")),
                Disposition(Text(candidate, "disposition")),
                Address(Text(candidate, "source-file", "sourceFile"))));
        }

        return found;
    }

    private static IEnumerable<JsonObject> Candidates(JsonNode? root)
    {
        switch (root)
        {
            case JsonObject single when single["csp-report"] is JsonObject legacy:
                yield return legacy;
                break;
            case JsonArray list:
                foreach (var item in list.OfType<JsonObject>())
                {
                    if (item["type"]?.GetValueKind() == System.Text.Json.JsonValueKind.String
                        && item["type"]!.GetValue<string>() == "csp-violation"
                        && item["body"] is JsonObject body)
                    {
                        yield return body;
                    }
                }

                break;
            default:
                break;
        }
    }

    private static string? Text(JsonObject node, params string[] names)
    {
        foreach (var name in names)
        {
            if (node[name] is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String)
            {
                return value.GetValue<string>();
            }
        }

        return null;
    }

    // Una directiva es una palabra en minúsculas con guiones (script-src-elem); cualquier otra cosa no es una directiva
    private static string Directive(string? value)
    {
        var name = value?.Split(' ', 2)[0] ?? string.Empty;
        return name.Length is > 0 and <= 40 && name.All(character => character is (>= 'a' and <= 'z') or '-') ? name : "unknown";
    }

    private static string Disposition(string? value) => value is "report" or "enforce" ? value : "unknown";

    /// <summary>
    /// Una dirección sin consulta ni fragmento. Lo que no es una dirección (<c>inline</c>, <c>eval</c>, <c>data</c>, <c>blob</c>) se conserva
    /// porque dice qué se bloqueó; un <c>data:</c> o un <c>blob:</c> con carga se recorta antes del contenido.
    /// </summary>
    private static string Address(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var text = value.Trim();
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
        {
            return Clean($"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}");
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        return Clean(colon > 0 ? text[..(colon + 1)] : text);
    }

    private static string Clean(string value)
    {
        var builder = new StringBuilder(Math.Min(value.Length, MaxLength));
        foreach (var character in value)
        {
            if (builder.Length == MaxLength)
            {
                break;
            }

            builder.Append(char.IsControl(character) || char.IsWhiteSpace(character) ? '?' : character);
        }

        return builder.ToString();
    }
}
