using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ShopCart.Host.Tests;

/// <summary>Emite tokens de acceso de prueba con la forma de los de Express, para que cada prueba cambie solo lo que quiere probar.</summary>
internal static class TestTokens
{
    /// <summary>Secreto de pruebas: el que usan las fábricas del Host.</summary>
    public const string Secret = "tests-only-access-secret-0123456789abcdef-tests-only-access-secret-0123456789abcdef";

    /// <summary>Pepper de pruebas con que se resumen los tokens de refresco.</summary>
    public const string Pepper = "tests-only-refresh-pepper-0123456789abcdef";

    /// <summary>Clave de pruebas con que se cifran los secretos del segundo factor.</summary>
    public const string MfaKey = "tests-only-second-factor-key-0123456789abcdef";

    public static string Sign(
        string role = "Administrator",
        string subject = "7",
        string issuer = "shopcart",
        string secret = Secret,
        string algorithm = SecurityAlgorithms.HmacSha256,
        TimeSpan? lifetime = null,
        bool withRole = true,
        string? keyId = null,
        int? version = null)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object> { ["sub"] = subject };
        if (withRole)
        {
            claims["role"] = role;
        }

        // Sin «ver», como los tokens emitidos antes de existir la versión
        if (version is not null)
        {
            claims["ver"] = version;
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Claims = claims,
            Issuer = issuer,
            IssuedAt = now.AddMinutes(-10),
            NotBefore = now.AddMinutes(-10),
            Expires = now + (lifetime ?? TimeSpan.FromMinutes(5)),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)) { KeyId = keyId }, algorithm),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>La firma de un token de cliente pegada a la carga de uno de administrador: el rol se cambió después de firmar.</summary>
    public static string TamperedPayload()
    {
        var customer = Sign(role: "Customer").Split('.');
        var administrator = Sign(role: "Administrator").Split('.');
        return $"{customer[0]}.{administrator[1]}.{customer[2]}";
    }

    public static string TruncatedSignature()
    {
        var parts = Sign().Split('.');
        return $"{parts[0]}.{parts[1]}.{parts[2][..^6]}";
    }

    public static string EmptySignature()
    {
        var parts = Sign().Split('.');
        return $"{parts[0]}.{parts[1]}.";
    }

    /// <summary>Un token sin firma (alg none): nunca debe aceptarse.</summary>
    public static string Unsigned()
    {
        static string Part(string json) => Base64UrlEncoder.Encode(json);
        var expires = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds();
        return $"{Part("{\"alg\":\"none\",\"typ\":\"JWT\"}")}.{Part($"{{\"sub\":\"7\",\"role\":\"Administrator\",\"iss\":\"shopcart\",\"exp\":{expires}}}")}.";
    }
}
