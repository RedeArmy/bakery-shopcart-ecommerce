using System.Globalization;
using System.Text.RegularExpressions;

namespace ShopCart.WebKernel;

/// <summary>
/// Un instante ISO 8601 con zona, como el <c>z.iso.datetime({ offset: true })</c> de Express: segundos obligatorios y la zona es «Z»
/// o ±HH:MM. Lo comparten la cadena de consulta y el cuerpo.
/// </summary>
internal static partial class IsoInstants
{
    /// <summary>Devuelve el instante en UTC y con milisegundos, que es lo que guardan las columnas DATETIME2(3).</summary>
    public static bool TryParse(string text, out DateTime instant)
    {
        instant = default;
        if (!Format().IsMatch(text) || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            return false;
        }

        var utc = value.UtcDateTime;
        instant = new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
        return true;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Format();
}
