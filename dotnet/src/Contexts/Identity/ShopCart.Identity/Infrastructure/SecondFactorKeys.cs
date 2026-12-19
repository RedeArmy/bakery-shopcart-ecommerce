// cspell:ignore HKDF HMACSHA
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Lo que se hace con la clave del segundo factor: cifrar y descifrar el secreto de cada cuenta, firmar el desafío que une los dos pasos
/// del inicio de sesión y resumir los códigos de recuperación. Cada uso deriva su propia subclave (HKDF) de la clave del entorno, así que
/// un resumen o una firma nunca sirve para descifrar un secreto ni al revés.
/// </summary>
internal sealed class SecondFactorKeys(IOptions<SecondFactorSettings> settings)
{
    /// <summary>Lo que dura el desafío: lo justo para escribir un código; pasado eso hay que empezar de nuevo con la contraseña.</summary>
    public static readonly TimeSpan ChallengeLifetime = TimeSpan.FromMinutes(5);

    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const char Separator = '.';

    private readonly Lazy<byte[]> _secretKey = new(() => Derive(settings.Value.EncryptionKey, "shopcart:second-factor:secret"));
    private readonly Lazy<byte[]> _challengeKey = new(() => Derive(settings.Value.EncryptionKey, "shopcart:second-factor:challenge"));
    private readonly Lazy<byte[]> _recoveryKey = new(() => Derive(settings.Value.EncryptionKey, "shopcart:second-factor:recovery"));

    /// <summary>Nonce, etiqueta y texto cifrado, en ese orden. El nonce es nuevo en cada cifrado.</summary>
    public byte[] Encrypt(byte[] secret)
    {
        var result = new byte[NonceBytes + TagBytes + secret.Length];
        var nonce = result.AsSpan(0, NonceBytes);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_secretKey.Value, TagBytes);
        aes.Encrypt(nonce, secret, result.AsSpan(NonceBytes + TagBytes), result.AsSpan(NonceBytes, TagBytes));
        return result;
    }

    public byte[] Decrypt(byte[] stored)
    {
        var plain = new byte[stored.Length - NonceBytes - TagBytes];
        using var aes = new AesGcm(_secretKey.Value, TagBytes);
        aes.Decrypt(stored.AsSpan(0, NonceBytes), stored.AsSpan(NonceBytes + TagBytes), stored.AsSpan(NonceBytes, TagBytes), plain);
        return plain;
    }

    /// <summary>El desafío es <c>idUser.expira</c> firmado: no se guarda nada, y solo vale si lo emitió este servicio y no ha vencido.</summary>
    public string IssueChallenge(int userId, DateTime now)
    {
        var payload = $"{userId}{Separator}{new DateTimeOffset(now, TimeSpan.Zero).Add(ChallengeLifetime).ToUnixTimeSeconds()}";
        return $"{Base64Url(Encoding.ASCII.GetBytes(payload))}{Separator}{Base64Url(HMACSHA256.HashData(_challengeKey.Value, Encoding.ASCII.GetBytes(payload)))}";
    }

    public int? ReadChallenge(string challenge, DateTime now)
    {
        var parts = challenge.Split(Separator);
        if (parts.Length != 2 || !TryFromBase64Url(parts[0], out var payload) || !TryFromBase64Url(parts[1], out var signature))
        {
            return null;
        }

        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_challengeKey.Value, payload), signature))
        {
            return null;
        }

        var fields = Encoding.ASCII.GetString(payload).Split(Separator);
        if (fields.Length != 2
            || !int.TryParse(fields[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var userId)
            || !long.TryParse(fields[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var expires)
            || expires <= new DateTimeOffset(now, TimeSpan.Zero).ToUnixTimeSeconds())
        {
            return null;
        }

        return userId;
    }

    /// <summary>El resumen que se guarda de un código de recuperación ya normalizado (mayúsculas, sin guiones).</summary>
    public string HashRecoveryCode(string normalized) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_recoveryKey.Value, Encoding.ASCII.GetBytes(normalized)));

    private static byte[] Derive(string key, string purpose) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(key), 32, salt: null, info: Encoding.ASCII.GetBytes(purpose));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromBase64Url(string text, out byte[] bytes)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
        try
        {
            bytes = Convert.FromBase64String(padded);
            return true;
        }
        catch (FormatException)
        {
            bytes = [];
            return false;
        }
    }
}
