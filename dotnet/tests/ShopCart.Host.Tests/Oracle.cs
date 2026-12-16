using System.Text.Json.Nodes;

namespace ShopCart.Host.Tests;

/// <summary>
/// Convierte lo que devuelven los procedimientos en el JSON que sirve Express (db → <c>camelRow</c> en backend/src/platform/http/serialise.ts):
/// claves en camelCase, bytes en base64 y las columnas JSON analizadas. Es el oráculo de paridad de las rutas migradas.
/// </summary>
internal static class Oracle
{
    /// <summary>IDBranch → idBranch, SKU → sku, RowVer → rowVer: se baja el grupo inicial de mayúsculas, menos su última letra si empieza otra palabra.</summary>
    public static string CamelKey(string key)
    {
        var run = key.TakeWhile(char.IsUpper).Count();
        if (run == 0)
        {
            return key;
        }

        var lowered = run > 1 && run < key.Length ? run - 1 : run;
        return key[..lowered].ToLowerInvariant() + key[lowered..];
    }

    public static JsonObject Row(IReadOnlyDictionary<string, object?> row, params string[] jsonColumns)
    {
        var result = new JsonObject();
        foreach (var (key, value) in row.Where(pair => pair.Key != "TotalCount"))
        {
            result[CamelKey(key)] = jsonColumns.Contains(key) && value is string json
                ? CamelDeep(JsonNode.Parse(json))
                : Value(key, value);
        }

        return result;
    }

    public static JsonArray Rows(IEnumerable<IReadOnlyDictionary<string, object?>> rows, params string[] jsonColumns) =>
        new([.. rows.Select(row => (JsonNode?)Row(row, jsonColumns))]);

    /// <summary>Compara el contenido, no el orden de las propiedades ni el tipo numérico con el que se construyó cada lado.</summary>
    public static bool SameJson(JsonNode? actual, JsonNode? expected) =>
        JsonNode.DeepEquals(Normalise(actual), Normalise(expected));

    private static JsonNode? Normalise(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    /// <summary>Express escribe solo la fecha de las columnas DATE, que por convención terminan en Date o en Start (<c>isDateColumn</c>).</summary>
    private static JsonNode? Value(string key, object? value) =>
        value is DateTime day && (key.EndsWith("Date", StringComparison.Ordinal) || key.EndsWith("Start", StringComparison.Ordinal))
            ? day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : Value(value);

    private static JsonNode? Value(object? value) => value switch
    {
        null => null,
        byte[] bytes => Convert.ToBase64String(bytes),
        // El controlador mssql de Node entrega los BIGINT como texto, para no perder precisión
        long big => big.ToString(System.Globalization.CultureInfo.InvariantCulture),
        // mssql entrega los DATETIME2 como Date y Express los escribe con toISOString(): UTC, milisegundos y «Z»
        DateTime instant => DateTime.SpecifyKind(instant, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture),
        _ => JsonValue.Create(value),
    };

    private static JsonNode? CamelDeep(JsonNode? node) => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(pair => KeyValuePair.Create(CamelKey(pair.Key), CamelDeep(pair.Value)))),
        JsonArray array => new JsonArray([.. array.Select(CamelDeep)]),
        _ => node?.DeepClone(),
    };
}
