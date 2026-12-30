namespace ShopCart.Migrator;

/// <summary>
/// Lee un <c>.env</c> como lo lee Node, que es quien lo escribe y lo usa en las demás herramientas: una variable por línea, comentarios
/// con <c>#</c>, comillas opcionales alrededor del valor.
/// </summary>
internal static class DotEnv
{
    public static IEnumerable<(string Name, string Value)> Parse(string content)
    {
        foreach (var raw in content.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (line.StartsWith('#') || equals <= 0)
            {
                continue;
            }

            var name = line[..equals].Trim();
            if (name.StartsWith("export ", StringComparison.Ordinal))
            {
                name = name["export ".Length..].Trim();
            }

            yield return (name, Value(line[(equals + 1)..].Trim()));
        }
    }

    private static string Value(string text)
    {
        if (text.Length > 1 && text[0] is '"' or '\'' or '`')
        {
            var closing = text.IndexOf(text[0], 1);
            if (closing > 0)
            {
                return text[1..closing];
            }
        }

        var comment = text.IndexOf('#', StringComparison.Ordinal);
        return comment < 0 ? text : text[..comment].TrimEnd();
    }
}
