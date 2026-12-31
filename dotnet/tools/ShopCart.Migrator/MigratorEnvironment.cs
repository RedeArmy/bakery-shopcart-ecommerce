using System.Collections;

namespace ShopCart.Migrator;

/// <summary>Las variables con las que trabaja la herramienta y la carpeta <c>db</c> de donde lee los scripts.</summary>
internal sealed record MigratorEnvironment(IReadOnlyDictionary<string, string> Variables, string ScriptsRoot)
{
    /// <summary>Solo para las pruebas, que no tienen un Azure SQL Database: recorren su camino sobre una base contenida.</summary>
    public bool? AsAzureSqlDatabase { get; init; }

    /// <summary>
    /// Las variables del proceso más las del <c>.env</c> de la raíz del repositorio, que no pisan a las ya definidas. En la imagen no hay
    /// repositorio: <c>DB_SCRIPTS_ROOT</c> dice dónde están los scripts y no hay <c>.env</c>.
    /// </summary>
    public static MigratorEnvironment FromProcess()
    {
        var variables = Environment.GetEnvironmentVariables()
            .Cast<DictionaryEntry>()
            .ToDictionary(entry => (string)entry.Key, entry => (string?)entry.Value ?? string.Empty, StringComparer.Ordinal);
        if (variables.TryGetValue("DB_SCRIPTS_ROOT", out var configured) && configured.Length > 0)
        {
            return new MigratorEnvironment(variables, configured);
        }

        var root = FindRepository(Directory.GetCurrentDirectory()) ?? FindRepository(AppContext.BaseDirectory)
            ?? Directory.GetCurrentDirectory();
        var file = Path.Combine(root, ".env");
        if (File.Exists(file))
        {
            foreach (var (name, value) in DotEnv.Parse(File.ReadAllText(file)))
            {
                variables.TryAdd(name, value);
            }
        }

        return new MigratorEnvironment(variables, Path.Combine(root, "db"));
    }

    private static string? FindRepository(string start)
    {
        var directory = new DirectoryInfo(start);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "db", "migrations")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName;
    }
}
