// cspell:ignore HMACSHA otpauth
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// La contraseña de un solo uso por tiempo de RFC 6238 con los valores que entienden todas las aplicaciones de autenticación: HMAC-SHA1,
/// pasos de 30 segundos y 6 dígitos. SHA-1 es aquí el algoritmo del estándar (el HMAC no sufre las colisiones de SHA-1), y cambiarlo
/// haría que las aplicaciones más usadas generaran códigos distintos.
/// </summary>
internal static class Totp
{
    public const int StepSeconds = 30;
    public const int Digits = 6;
    public const int SecretBytes = 20;

    private const int Modulus = 1_000_000;

    public static long StepOf(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds() / StepSeconds;

    public static string Compute(byte[] secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[20];
#pragma warning disable CA5350, S4790 // HMAC-SHA1 es lo que fija RFC 6238; ver el resumen de la clase
        HMACSHA1.HashData(secret, counter, hash);
#pragma warning restore CA5350, S4790
        var offset = hash[^1] & 0x0F;
        var binary = BinaryPrimitives.ReadInt32BigEndian(hash.Slice(offset, 4)) & 0x7FFFFFFF;
        return (binary % Modulus).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// El paso al que corresponde el código, o nada. Acepta el paso actual y el anterior y el siguiente (un reloj de 30 segundos
    /// adelantado o atrasado). Compara los tres sin cortar al primero y en tiempo constante.
    /// </summary>
    public static long? Match(byte[] secret, string code, long currentStep)
    {
        long? matched = null;
        var given = Encoding.ASCII.GetBytes(code);
        for (var offset = -1L; offset <= 1; offset++)
        {
            var expected = Encoding.ASCII.GetBytes(Compute(secret, currentStep + offset));
            if (CryptographicOperations.FixedTimeEquals(expected, given))
            {
                matched = currentStep + offset;
            }
        }

        return matched;
    }

    public static bool LooksLikeCode(string value) => value.Length == Digits && value.All(char.IsAsciiDigit);

    /// <summary>La dirección que lee la aplicación de autenticación (el código QR contiene lo mismo).</summary>
    public static string ProvisioningUri(string issuer, string account, string secretBase32) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secretBase32}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
}

/// <summary>Base32 de RFC 4648 sin relleno, que es como se escribe un secreto para una aplicación de autenticación.</summary>
internal static class Base32
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(ReadOnlySpan<byte> data)
    {
        var builder = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bits = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5)
            {
                builder.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }

        if (bits > 0)
        {
            builder.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        }

        return builder.ToString();
    }
}
