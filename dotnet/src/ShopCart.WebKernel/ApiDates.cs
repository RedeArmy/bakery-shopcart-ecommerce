using System.Globalization;

namespace ShopCart.WebKernel;

/// <summary>Las fechas de la API se escriben como las de Express (<c>toISOString()</c>): UTC, con milisegundos y una «Z» al final.</summary>
public static class ApiDates
{
    public static string Instant(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string? Instant(DateTime? utc) => utc is { } value ? Instant(value) : null;
}
