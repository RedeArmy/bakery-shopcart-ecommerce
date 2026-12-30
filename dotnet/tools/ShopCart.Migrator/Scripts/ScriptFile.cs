// cspell:ignore FEFF
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ShopCart.Migrator.Scripts;

/// <summary>Las migraciones (V) van antes que las semillas (S).</summary>
public enum ScriptType
{
    V,
    S,
}

/// <summary>Un script de la carpeta db. El contenido tiene fin de línea LF: es el que se envía al servidor y el que se resume.</summary>
public sealed partial record ScriptFile(ScriptType Type, int Number, string FileName, string Description, string Content, string Checksum)
{
    /// <summary>
    /// Sin marca BOM y con fin de línea LF: así el mismo archivo da la misma suma en Windows y en Linux. Es la regla con la que están
    /// anotadas las bases existentes: cambiarla las haría pasar por modificadas.
    /// </summary>
    public static string Normalise(string text) =>
        text.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    public static string ChecksumOf(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalise(text))));

    /// <summary>Primero las migraciones y después las semillas, cada grupo por su número.</summary>
    public static IReadOnlyList<ScriptFile> Discover(string databaseRoot)
    {
        ScriptFile[] scripts =
        [
            .. Load(Path.Combine(databaseRoot, "migrations"), ScriptType.V),
            .. Load(Path.Combine(databaseRoot, "seed"), ScriptType.S),
        ];

        var repeated = scripts.GroupBy(script => (script.Type, script.Number)).FirstOrDefault(group => group.Count() > 1);
        return repeated is null
            ? [.. scripts.OrderBy(script => script.Type).ThenBy(script => script.Number)]
            : throw new MigrationException("DUPLICATE_SCRIPT_NUMBER", $"{repeated.Last().FileName}: its number is used twice");
    }

    private static IEnumerable<ScriptFile> Load(string directory, ScriptType type)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (var path in Directory.GetFiles(directory, "*.sql").Order(StringComparer.Ordinal))
        {
            var fileName = Path.GetFileName(path);
            var match = NamePattern().Match(fileName);
            if (!match.Success || match.Groups[1].Value != type.ToString())
            {
                throw new MigrationException("INVALID_SCRIPT_NAME", $"{path} does not follow the {type}####__descriptor.sql pattern");
            }

            var content = Normalise(File.ReadAllText(path));
            yield return new ScriptFile(
                type, int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), fileName, match.Groups[3].Value, content, ChecksumOf(content));
        }
    }

    [GeneratedRegex(@"^([VS])([0-9]{4})__([A-Za-z0-9_]+)\.sql$")]
    private static partial Regex NamePattern();
}
