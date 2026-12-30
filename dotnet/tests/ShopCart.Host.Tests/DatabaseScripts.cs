using System.Text.RegularExpressions;

using ShopCart.Migrator.Scripts;

namespace ShopCart.Host.Tests;

/// <summary>Localiza los archivos del repositorio y los procedimientos de referencia de las pruebas.</summary>
internal static partial class DatabaseScripts
{
    private static readonly string Root = FindRoot();

    /// <summary>
    /// Los procedimientos que ya no existen en la base del producto pero que siguen siendo el oráculo de las pruebas de paridad: lo
    /// que ahora responde o escribe .NET se compara con lo que ellos hacían. Viven junto a las pruebas y se aplican después de los objetos.
    /// </summary>
    public static IEnumerable<string> ReferenceProcedures() =>
        Directory.GetFiles(Path.Combine(Root, "dotnet", "tests", "ShopCart.Host.Tests", "ReferenceProcedures"), "R*.sql").OrderBy(Number);

    public static IEnumerable<int> MigrationNumbers() =>
        ScriptFile.Discover(RepositoryFile("db")).Where(script => script.Type == ScriptType.V).Select(script => script.Number);

    public static string RepositoryFile(params string[] segments) => Path.Combine([Root, .. segments]);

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

    [GeneratedRegex(@"^R(\d+)__")]
    private static partial Regex ScriptNumber();
}
