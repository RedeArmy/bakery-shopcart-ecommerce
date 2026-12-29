using System.Text.RegularExpressions;

namespace ShopCart.Host.Tests;

/// <summary>Localiza y ordena los scripts de la base como lo hace el ejecutor Node de db/runner.</summary>
internal static partial class DatabaseScripts
{
    private static readonly string Root = FindRoot();

    public static IEnumerable<string> InExecutionOrder()
    {
        var migrations = Directory.GetFiles(Path.Combine(Root, "db", "migrations"), "V*.sql");
        var objects = Directory.GetFiles(Path.Combine(Root, "db", "objects"), "R*.sql", SearchOption.AllDirectories);
        var seeds = Directory.GetFiles(Path.Combine(Root, "db", "seed"), "S*.sql");
        return new[] { migrations, objects, seeds }.SelectMany(group => group.OrderBy(Number));
    }

    /// <summary>
    /// Los procedimientos que ya no existen en la base del producto pero que siguen siendo el oráculo de las pruebas de paridad: lo
    /// que ahora responde o escribe .NET se compara con lo que ellos hacían. Viven junto a las pruebas y se aplican después de los objetos.
    /// </summary>
    public static IEnumerable<string> ReferenceProcedures() =>
        Directory.GetFiles(Path.Combine(Root, "dotnet", "tests", "ShopCart.Host.Tests", "ReferenceProcedures"), "R*.sql").OrderBy(Number);

    /// <summary>Las tablas de control que el ejecutor Node crea antes de la primera migración, leídas de su propio código para no duplicarlas.</summary>
    public static string ControlTables()
    {
        var source = File.ReadAllText(RepositoryFile("db", "runner", "src", "control-tables.ts"));
        var start = source.IndexOf('`') + 1;
        var end = source.LastIndexOf('`');
        return source[start..end];
    }

    public static IEnumerable<int> MigrationNumbers() =>
        Directory.GetFiles(Path.Combine(Root, "db", "migrations"), "V*.sql").Select(Number);

    public static string RepositoryFile(params string[] segments) => Path.Combine([Root, .. segments]);

    /// <summary>Parte un script en lotes por las líneas que solo dicen GO: CREATE PROCEDURE debe ser la primera sentencia de su lote.</summary>
    public static IEnumerable<string> Batches(string script)
    {
        var current = new List<string>();
        foreach (var line in script.ReplaceLineEndings("\n").Split('\n'))
        {
            if (line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
            {
                if (Flush(current) is { } batch)
                {
                    yield return batch;
                }
            }
            else
            {
                current.Add(line);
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

    private static int Number(string path) => int.Parse(ScriptNumber().Match(Path.GetFileName(path)).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "db", "migrations")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }

    [GeneratedRegex(@"^[VRS](\d+)__")]
    private static partial Regex ScriptNumber();
}
