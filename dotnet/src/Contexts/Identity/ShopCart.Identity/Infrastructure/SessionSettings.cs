using Microsoft.Extensions.Configuration;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// La configuración de las sesiones, con las mismas variables que usa Express: el pepper con que se resume el token de refresco (el
/// mismo, para que un token emitido por un backend lo reconozca el otro), su vida y si la cookie solo viaja por https.
/// </summary>
public sealed class SessionSettings
{
    public const int MinimumPepperLength = 24;

    public string Pepper { get; set; } = string.Empty;

    public int RefreshDays { get; set; } = 7;

    /// <summary>Solo con https: por http el navegador descartaría la cookie.</summary>
    public bool SecureCookie { get; set; }

    internal static void Read(SessionSettings settings, IConfiguration configuration)
    {
        settings.Pepper = configuration["JWT_REFRESH_PEPPER"] ?? configuration["Jwt:RefreshPepper"] ?? string.Empty;
        settings.RefreshDays = int.TryParse(configuration["REFRESH_TOKEN_DAYS"], out var days) && days > 0 ? days : 7;
        settings.SecureCookie = Uri.TryCreate(configuration["APP_PUBLIC_URL"], UriKind.Absolute, out var publicUrl) && publicUrl.Scheme == Uri.UriSchemeHttps;
    }
}
