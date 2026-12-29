using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Serialization;

namespace ShopCart.Host.Tests;

/// <summary>
/// Comprueba una respuesta contra <c>docs/api/openapi/openapi.yaml</c> (ADR-0011): la operación existe, el estado está documentado
/// y el cuerpo tiene la forma del esquema. Cubre el subconjunto de OpenAPI que usa el contrato.
/// </summary>
internal sealed class OpenApiContract
{
    private readonly Dictionary<object, object> _spec;

    private OpenApiContract(Dictionary<object, object> spec) => _spec = spec;

    public static OpenApiContract Load() =>
        new(new DeserializerBuilder().Build().Deserialize<Dictionary<object, object>>(File.ReadAllText(DatabaseScripts.RepositoryFile("docs", "api", "openapi", "openapi.yaml"))));

    /// <summary>Cada operación del contrato: su método en mayúsculas y la plantilla de su ruta.</summary>
    public IEnumerable<(string Method, string Path)> Operations()
    {
        string[] methods = ["get", "post", "put", "patch", "delete"];
        foreach (var (path, item) in Child(_spec, "paths")!)
        {
            foreach (var method in ((Dictionary<object, object>)item).Keys.Cast<string>().Where(methods.Contains))
            {
                yield return (method.ToUpperInvariant(), (string)path);
            }
        }
    }

    /// <summary>Lista vacía si la respuesta cumple el contrato; si no, cada desviación en una línea.</summary>
    public IReadOnlyList<string> Check(string method, string path, int status, JsonNode? body)
    {
        var operation = FindOperation(method, path);
        if (operation is null)
        {
            return [$"{method} {path} is not an operation of the contract"];
        }

        var responses = Child(operation, "responses");
        var response = responses is null ? null : Child(responses, status.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (response is null)
        {
            return [$"{method} {path} does not document the status {status}"];
        }

        var schema = Child(Child(Child(Resolve(response), "content"), "application/json"), "schema");
        if (schema is null)
        {
            return [];
        }

        var problems = new List<string>();
        Validate(schema, body, "$", problems);
        return problems;
    }

    private Dictionary<object, object>? FindOperation(string method, string path)
    {
        var paths = Child(_spec, "paths");
        if (paths is null)
        {
            return null;
        }

        foreach (var (template, item) in paths)
        {
            var pattern = "^" + Regex.Replace(Regex.Escape((string)template), @"\\\{[^}]+\}", "[^/]+") + "$";
            if (Regex.IsMatch(path, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)) && item is Dictionary<object, object> operations)
            {
                return Child(operations, method.ToLowerInvariant());
            }
        }

        return null;
    }

    private void Validate(Dictionary<object, object> schema, JsonNode? node, string where, List<string> problems)
    {
        schema = Resolve(schema);
        if (node is null)
        {
            if (!Flag(schema, "nullable"))
            {
                problems.Add($"{where} is null but the contract does not allow it");
            }

            return;
        }

        if (schema.TryGetValue("allOf", out var allOf) && allOf is List<object> parts)
        {
            foreach (var part in parts.OfType<Dictionary<object, object>>())
            {
                Validate(part, node, where, problems);
            }
        }

        var type = schema.TryGetValue("type", out var declared) ? declared as string : null;
        switch (type)
        {
            case "object":
                ValidateObject(schema, node, where, problems);
                break;
            case "array":
                ValidateArray(schema, node, where, problems);
                break;
            case "string" when !Is(node, JsonValueKind.String):
            case "boolean" when !Is(node, JsonValueKind.True) && !Is(node, JsonValueKind.False):
            case "integer" when !IsInteger(node):
            case "number" when !Is(node, JsonValueKind.Number):
                problems.Add($"{where} should be {type} but is {node.GetValueKind()}");
                break;
        }
    }

    private void ValidateObject(Dictionary<object, object> schema, JsonNode node, string where, List<string> problems)
    {
        if (node is not JsonObject json)
        {
            problems.Add($"{where} should be an object but is {node.GetValueKind()}");
            return;
        }

        if (schema.TryGetValue("required", out var required) && required is List<object> names)
        {
            problems.AddRange(names.Cast<string>().Where(name => !json.ContainsKey(name)).Select(name => $"{where}.{name} is required and missing"));
        }

        if (Child(schema, "properties") is not { } properties)
        {
            return;
        }

        foreach (var (name, value) in properties)
        {
            if (value is Dictionary<object, object> child && json.TryGetPropertyValue((string)name, out var member))
            {
                Validate(child, member, $"{where}.{name}", problems);
            }
        }
    }

    private void ValidateArray(Dictionary<object, object> schema, JsonNode node, string where, List<string> problems)
    {
        if (node is not JsonArray array)
        {
            problems.Add($"{where} should be an array but is {node.GetValueKind()}");
            return;
        }

        if (Child(schema, "items") is not { } items)
        {
            return;
        }

        for (var index = 0; index < array.Count; index++)
        {
            Validate(items, array[index], $"{where}[{index}]", problems);
        }
    }

    private Dictionary<object, object> Resolve(Dictionary<object, object> node)
    {
        while (node.TryGetValue("$ref", out var reference) && reference is string pointer && pointer.StartsWith("#/", StringComparison.Ordinal))
        {
            Dictionary<object, object>? current = _spec;
            foreach (var segment in pointer[2..].Split('/'))
            {
                current = current is null ? null : Child(current, segment);
            }

            node = current ?? throw new InvalidOperationException($"The reference {pointer} does not exist in the contract.");
        }

        return node;
    }

    private static Dictionary<object, object>? Child(Dictionary<object, object>? node, string key) =>
        node is not null && node.TryGetValue(key, out var value) ? value as Dictionary<object, object> : null;

    private static bool Flag(Dictionary<object, object> schema, string key) =>
        schema.TryGetValue(key, out var value) && value is string text && bool.TryParse(text, out var flag) && flag;

    private static bool Is(JsonNode node, JsonValueKind kind) => node.GetValueKind() == kind;

    private static bool IsInteger(JsonNode node) =>
        node is JsonValue value && value.TryGetValue<long>(out _);
}
