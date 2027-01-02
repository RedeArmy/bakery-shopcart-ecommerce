using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace ShopCart.WebKernel;

/// <summary>
/// Lee el cuerpo JSON de una escritura con las reglas de Zod del backend Express: los campos que sobran se ignoran, cada campo que no
/// cumple deja su error en la lista y un tipo equivocado nunca se convierte.
/// </summary>
public sealed partial class BodyReader
{
    private readonly JsonElement _body;
    private readonly List<ValidationIssue> _issues;
    private readonly string _prefix = string.Empty;

    private BodyReader(JsonElement body)
    {
        _body = body;
        _issues = [];
        if (body.ValueKind != JsonValueKind.Object)
        {
            _issues.Add(new ValidationIssue(string.Empty, "Expected object"));
        }
    }

    // El lector de un elemento de una lista: anota en la misma lista de errores, con la ruta por delante (attributes.0.name)
    private BodyReader(JsonElement body, List<ValidationIssue> issues, string prefix)
    {
        _body = body;
        _issues = issues;
        _prefix = prefix;
        if (body.ValueKind != JsonValueKind.Object)
        {
            _issues.Add(new ValidationIssue(prefix.TrimEnd('.'), "Expected object"));
        }
    }

    public IReadOnlyList<ValidationIssue> Issues => _issues;

    /// <summary>El lector del cuerpo, o nulo si no es JSON bien formado.</summary>
    public static async Task<BodyReader?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType())
        {
            return new BodyReader(default);
        }

        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
            return new BodyReader(document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Fail(string path, string message) => _issues.Add(new ValidationIssue(_prefix + path, message));

    /// <summary>Un texto obligatorio, sin espacios sobrantes, de 1 a <paramref name="maxLength"/> caracteres.</summary>
    public string RequiredText(string name, int maxLength)
    {
        if (!TryGet(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            FailField(name, "Expected string");
            return string.Empty;
        }

        var text = value.GetString()!.Trim();
        if (text.Length == 0 || text.Length > maxLength)
        {
            Fail(name, $"{name} must have between 1 and {maxLength} characters");
        }

        return text;
    }

    /// <summary>Un texto obligatorio tal como llega, sin recortar: una contraseña puede empezar o terminar con espacios.</summary>
    public string RequiredSecret(string name, int minLength, int maxLength)
    {
        if (!TryGet(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            FailField(name, "Expected string");
            return string.Empty;
        }

        var text = value.GetString()!;
        if (text.Length < minLength || text.Length > maxLength)
        {
            Fail(name, $"{name} must have between {minLength} and {maxLength} characters");
        }

        return text;
    }

    /// <summary>Un texto recortado que puede faltar o ser nulo, pero que vacío sigue siendo vacío: el formato lo juzga quien llama.</summary>
    public string? OptionalTrimmed(string name)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString()!.Trim();
        }

        FailField(name, "Expected string");
        return null;
    }

    /// <summary>Un texto que puede faltar o ser nulo; vacío cuenta como nulo, que es como se guarda.</summary>
    public string? OptionalText(string name, int maxLength)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            FailField(name, "Expected string");
            return null;
        }

        var text = value.GetString()!.Trim();
        if (text.Length > maxLength)
        {
            Fail(name, $"{name} must have at most {maxLength} characters");
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// Un entero positivo que puede faltar o ser nulo. Como <c>z.coerce.number()</c>, admite el número escrito como texto.
    /// </summary>
    public int? OptionalId(string name)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var number = 0;
        var isWhole = value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out number),
            JsonValueKind.String => int.TryParse(value.GetString(), System.Globalization.CultureInfo.InvariantCulture, out number),
            _ => false,
        };
        if (isWhole && number > 0)
        {
            return number;
        }

        Fail(name, $"{name} must be a positive integer");
        return null;
    }

    /// <summary>Un entero positivo obligatorio, con las mismas reglas que <see cref="OptionalId"/>.</summary>
    public int RequiredId(string name)
    {
        var before = _issues.Count;
        var id = OptionalId(name);
        if (id is null && _issues.Count == before)
        {
            FailField(name, $"{name} must be a positive integer");
        }

        return id ?? 0;
    }

    /// <summary>Un entero obligatorio de <paramref name="minimum"/> en adelante. No admite nulo ni texto, como <c>z.number().int()</c>.</summary>
    public int RequiredWhole(string name, int minimum)
    {
        if (TryGet(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= minimum)
        {
            return number;
        }

        FailField(name, $"{name} must be an integer of at least {minimum}");
        return minimum;
    }

    /// <summary>Un entero obligatorio entre los límites. No admite nulo ni texto, como <c>z.number().int().min().max()</c>.</summary>
    public int RequiredWhole(string name, int minimum, int maximum)
    {
        if (TryGet(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= minimum && number <= maximum)
        {
            return number;
        }

        FailField(name, $"{name} must be an integer between {minimum} and {maximum}");
        return minimum;
    }

    /// <summary>Una lista obligatoria de enteros distintos entre los límites, de cero a <paramref name="maximumCount"/> elementos.</summary>
    public IReadOnlyList<int> RequiredWholes(string name, int minimum, int maximum, int maximumCount)
    {
        var numbers = new SortedSet<int>();
        var valid = TryGet(name, out var value) && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= maximumCount
            && value.EnumerateArray().All(item =>
                item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number) && number >= minimum && number <= maximum
                && numbers.Add(number));
        if (valid)
        {
            return [.. numbers];
        }

        FailField(name, $"{name} must be a list of at most {maximumCount} different integers between {minimum} and {maximum}");
        return [];
    }

    /// <summary>Un entero entre los límites que, si falta, vale <paramref name="fallback"/>. No admite nulo ni texto.</summary>
    public int Whole(string name, int minimum, int maximum, int fallback)
    {
        if (!TryGet(name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= minimum && number <= maximum)
        {
            return number;
        }

        FailField(name, $"{name} must be an integer between {minimum} and {maximum}");
        return fallback;
    }

    [GeneratedRegex(@"^[0-9]{1,16}\.[0-9]{2}$")]
    private static partial Regex MoneyFormat();

    /// <summary>Un importe obligatorio, escrito como texto con dos decimales (ADR-0020). Devuelve el texto tal como llegó.</summary>
    public string RequiredMoney(string name)
    {
        if (TryGet(name, out var value) && value.ValueKind == JsonValueKind.String && MoneyFormat().IsMatch(value.GetString()!))
        {
            return value.GetString()!;
        }

        FailField(name, "Amounts are decimal strings such as \"145.00\"");
        return "0.00";
    }

    /// <summary>Un importe que, si falta, vale <paramref name="fallback"/>. No admite nulo, como <c>money.default(...)</c> de Zod.</summary>
    public string OptionalMoney(string name, string fallback) => TryGet(name, out _) ? RequiredMoney(name) : fallback;

    /// <summary>
    /// Un entero positivo que puede faltar o ser nulo. A diferencia de <see cref="OptionalId"/> no admite el número escrito como texto,
    /// como <c>z.number().int().positive().nullish()</c>.
    /// </summary>
    public int? OptionalPositive(string name)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0)
        {
            return number;
        }

        Fail(name, $"{name} must be a positive integer");
        return null;
    }

    /// <summary>Un instante ISO 8601 con zona obligatorio, en UTC (véase <see cref="IsoInstants"/>).</summary>
    public DateTime RequiredInstant(string name)
    {
        if (TryGet(name, out var value) && value.ValueKind == JsonValueKind.String && IsoInstants.TryParse(value.GetString()!, out var instant))
        {
            return instant;
        }

        FailField(name, "Invalid ISO datetime");
        return default;
    }

    /// <summary>Una de las opciones permitidas, como el <c>z.enum</c> de Express. Distingue mayúsculas.</summary>
    public string RequiredChoice(string name, IReadOnlyList<string> allowed)
    {
        if (TryGet(name, out var value) && value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString()!, StringComparer.Ordinal))
        {
            return value.GetString()!;
        }

        FailField(name, $"Expected one of: {string.Join(", ", allowed)}");
        return allowed[0];
    }

    /// <summary>Una de las opciones permitidas que puede faltar, pero no ser nula. Distingue mayúsculas.</summary>
    public string? OptionalChoice(string name, IReadOnlyList<string> allowed) => TryGet(name, out _) ? RequiredChoice(name, allowed) : null;

    /// <summary>Un día <c>yyyy-MM-dd</c> que puede faltar o ser nulo, como <c>z.iso.date().nullish()</c>.</summary>
    public DateOnly? OptionalDay(string name)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String
            && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
        {
            return day;
        }

        Fail(name, "Expected an ISO 8601 date, such as 2026-03-01");
        return null;
    }

    /// <summary>Una lista que puede faltar o ser nula, con un lector por elemento.</summary>
    public IReadOnlyList<BodyReader>? OptionalList(string name, int maxItems)
    {
        if (!TryGet(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            FailField(name, "Expected array");
            return null;
        }

        if (value.GetArrayLength() > maxItems)
        {
            Fail(name, $"{name} must have at most {maxItems} items");
            return null;
        }

        return [.. value.EnumerateArray().Select((item, index) => new BodyReader(item, _issues, $"{_prefix}{name}.{index}."))];
    }

    public bool RequiredFlag(string name)
    {
        if (TryGet(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        FailField(name, "Expected boolean");
        return false;
    }

    /// <summary>Un indicador que puede faltar, pero no ser nulo ni otra cosa que un booleano.</summary>
    public bool? OptionalFlag(string name)
    {
        if (!TryGet(name, out var value))
        {
            return null;
        }

        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        FailField(name, "Expected boolean");
        return null;
    }

    private bool TryGet(string name, out JsonElement value)
    {
        value = default;
        return _body.ValueKind == JsonValueKind.Object && _body.TryGetProperty(name, out value);
    }

    // Si el cuerpo entero no es un objeto, ya hay un error: no se repite uno por campo
    private void FailField(string name, string message)
    {
        if (_body.ValueKind == JsonValueKind.Object)
        {
            Fail(name, message);
        }
    }
}
