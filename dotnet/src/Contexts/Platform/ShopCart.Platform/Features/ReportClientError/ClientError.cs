using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ShopCart.Platform.Features.ReportClientError;

/// <summary>Lo que se registra de un error del navegador, ya saneado.</summary>
internal sealed record ClientError(string Kind, string Message, string Page, string Stack);

/// <summary>
/// El informe lo escribe cualquiera que llegue a la ruta, así que de él solo se toman campos conocidos: sin la consulta ni el fragmento de
/// las direcciones (pueden llevar un token), sin correos, sin caracteres de control y con un largo máximo, para que lo que acaba en el
/// registro no falsifique líneas ni guarde datos de una persona.
/// </summary>
internal static partial class ClientErrors
{
    private const int MaxMessage = 300;
    private const int MaxPage = 200;
    private const int MaxStack = 1500;

    private static readonly string[] Kinds = ["render", "error", "unhandledrejection"];

    /// <summary>Null si no hay un mensaje que registrar.</summary>
    public static ClientError? Read(JsonNode? root)
    {
        if (root is not JsonObject report || Text(report, "message") is not { } message || string.IsNullOrWhiteSpace(message))
        {
            return null;
        }

        var kind = Text(report, "kind") ?? string.Empty;
        return new ClientError(
            Kinds.Contains(kind, StringComparer.Ordinal) ? kind : "unknown",
            Clean(message, MaxMessage),
            Clean(Text(report, "page") ?? string.Empty, MaxPage),
            Clean(Text(report, "stack") ?? string.Empty, MaxStack));
    }

    private static string? Text(JsonObject node, string name) =>
        node[name] is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.String ? value.GetValue<string>() : null;

    private static string Clean(string value, int maximum)
    {
        // Se recorta antes de buscar patrones, para que el trabajo no dependa del largo de lo que llega
        var text = value.Length > maximum * 2 ? value[..(maximum * 2)] : value;
        text = Email().Replace(QueryOrFragment().Replace(text, string.Empty), "[email]");
        var characters = text.Take(maximum).Select(character => char.IsControl(character) ? ' ' : character);
        return new string([.. characters]);
    }

    [GeneratedRegex(@"[?#][^\s:)]*", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex QueryOrFragment();

    [GeneratedRegex(@"[^\s@/:()]+@[^\s@/:()]+\.[A-Za-z]{2,}", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Email();
}
