namespace ShopCart.Migrator.Tests;

internal static class Repository
{
    public static readonly string Root = Find();

    public static string File(params string[] segments) => Path.Combine([Root, .. segments]);

    private static string Find()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "db", "migrations")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}

/// <summary>Una carpeta db desechable con los scripts que cada prueba necesita.</summary>
internal sealed class ScriptsFolder : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("shopcart-migrator-").FullName;

    public ScriptsFolder Write(string folder, string fileName, string content)
    {
        var directory = Directory.CreateDirectory(Path.Combine(Root, folder));
        File.WriteAllText(Path.Combine(directory.FullName, fileName), content);
        return this;
    }

    public void Delete(string folder, string fileName) => File.Delete(Path.Combine(Root, folder, fileName));

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
