using Microsoft.Extensions.Configuration;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Secreto con el que se firma el token de acceso y su vida. Son los mismos <c>JWT_ACCESS_SECRET</c> y <c>ACCESS_TOKEN_MINUTES</c> que
/// usa Express: mientras los dos backends conviven, un token emitido por uno lo acepta el otro.
/// </summary>
public sealed class AccessTokenSettings
{
    public const int MinimumSecretLength = 24;

    public string Secret { get; set; } = string.Empty;

    /// <summary>
    /// La llave que se retira en una rotación (<c>JWT_ACCESS_SECRET_PREVIOUS</c>): sigue verificando los tokens que ya salieron, pero ya no firma.
    /// Se quita cuando pasa la vida de un token de acceso.
    /// </summary>
    public string? PreviousSecret { get; set; }

    /// <summary>Minutos de vida del token de acceso (15 si no se configura, como en Express).</summary>
    public int Minutes { get; set; } = 15;

    internal static string? Read(IConfiguration configuration) => configuration["JWT_ACCESS_SECRET"] ?? configuration["Jwt:AccessSecret"];

    internal static string? ReadPrevious(IConfiguration configuration) =>
        configuration["JWT_ACCESS_SECRET_PREVIOUS"] ?? configuration["Jwt:AccessSecretPrevious"];

    internal static int ReadMinutes(IConfiguration configuration) =>
        int.TryParse(configuration["ACCESS_TOKEN_MINUTES"] ?? configuration["Jwt:AccessMinutes"], out var minutes) && minutes > 0 ? minutes : 15;
}
