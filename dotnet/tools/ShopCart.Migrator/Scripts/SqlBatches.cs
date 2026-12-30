namespace ShopCart.Migrator.Scripts;

/// <summary>Separa un script en lotes por las líneas que solo dicen GO: algunas sentencias exigen ser la primera de su lote.</summary>
public static class SqlBatches
{
    public static IEnumerable<string> Split(string script)
    {
        var current = new List<string>();
        foreach (var line in ScriptFile.Normalise(script).Split('\n'))
        {
            if (!line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
            {
                current.Add(line);
                continue;
            }

            if (Flush(current) is { } batch)
            {
                yield return batch;
            }
        }

        if (Flush(current) is { } last)
        {
            yield return last;
        }
    }

    private static string? Flush(List<string> lines)
    {
        var text = string.Join('\n', lines).Trim();
        lines.Clear();
        return text.Length == 0 ? null : text;
    }
}
