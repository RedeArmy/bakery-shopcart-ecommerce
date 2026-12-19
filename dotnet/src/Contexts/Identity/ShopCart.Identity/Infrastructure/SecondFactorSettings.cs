using Microsoft.Extensions.Configuration;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// La configuración del segundo factor del personal. La clave cifra los secretos guardados en la base de datos: sin ella un volcado no
/// sirve, y con ella cualquiera podría leerlos, así que vive solo en el entorno, igual que el secreto del token y el pepper.
/// </summary>
public sealed class SecondFactorSettings
{
    public const int MinimumKeyLength = 24;

    public string EncryptionKey { get; set; } = string.Empty;

    /// <summary>
    /// Si el personal debe tener segundo factor para entrar. Apagado solo en desarrollo y pruebas: una cuenta que ya lo activó lo sigue
    /// necesitando aunque esto esté apagado, y nadie queda obligado a activarlo.
    /// </summary>
    public bool RequiredForStaff { get; set; } = true;

    internal static void Read(SecondFactorSettings settings, IConfiguration configuration)
    {
        settings.EncryptionKey = configuration["MFA_ENCRYPTION_KEY"] ?? configuration["Mfa:EncryptionKey"] ?? string.Empty;
        var mode = configuration["STAFF_SECOND_FACTOR"] ?? configuration["Mfa:StaffSecondFactor"];
        settings.RequiredForStaff = !string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase);
    }
}
