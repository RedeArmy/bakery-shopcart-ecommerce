using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Hash argon2id con los parámetros y el formato PHC de <c>@node-rs/argon2</c> (19 MiB, 2 pasadas, 1 carril; recomendación de
/// OWASP). Verifica con los parámetros que trae cada hash, así que lee tanto lo que guardó Express como lo que guarda este backend.
/// </summary>
internal static class Argon2idPasswordHasher
{
    private const int MemoryKib = 19456;
    private const int Passes = 2;
    private const int Lanes = 1;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static Task<string> HashAsync(string password) => HashAsync(password, RandomNumberGenerator.GetBytes(SaltBytes));

    /// <summary>Con la sal dada, para compararlo con un hash conocido.</summary>
    public static async Task<string> HashAsync(string password, byte[] salt)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = MemoryKib,
            Iterations = Passes,
            DegreeOfParallelism = Lanes,
        };
        var hash = await argon2.GetBytesAsync(HashBytes);
        return $"$argon2id$v=19$m={MemoryKib},t={Passes},p={Lanes}${Encode(salt)}${Encode(hash)}";
    }

    /// <summary>
    /// Comprueba la contraseña contra un hash PHC. Un hash con otro formato, otro algoritmo o parámetros fuera de rango nunca deja entrar:
    /// se trata como contraseña incorrecta, igual que en Express. La comparación es de tiempo constante.
    /// </summary>
    public static async Task<bool> VerifyAsync(string stored, string password)
    {
        var parts = stored.Split('$');
        if (parts is not ["", "argon2id", "v=19", var parameters, var salt, var expected]
            || !TryParameters(parameters, out var memory, out var passes, out var lanes)
            || !TryDecode(salt, out var saltBytes)
            || !TryDecode(expected, out var expectedBytes)
            || saltBytes.Length < 8
            || expectedBytes.Length is < 16 or > 64)
        {
            return false;
        }

        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = saltBytes,
            MemorySize = memory,
            Iterations = passes,
            DegreeOfParallelism = lanes,
        };
        var actual = await argon2.GetBytesAsync(expectedBytes.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expectedBytes);
    }

    // Topes que una cuenta legítima nunca alcanza: un hash alterado no debe poder agotar la memoria del servicio
    private static bool TryParameters(string text, out int memory, out int passes, out int lanes)
    {
        (memory, passes, lanes) = (0, 0, 0);
        var fields = text.Split(',');
        return fields is [var m, var t, var p]
            && m.StartsWith("m=", StringComparison.Ordinal) && int.TryParse(m.AsSpan(2), out memory) && memory is >= 8 and <= 262144
            && t.StartsWith("t=", StringComparison.Ordinal) && int.TryParse(t.AsSpan(2), out passes) && passes is >= 1 and <= 10
            && p.StartsWith("p=", StringComparison.Ordinal) && int.TryParse(p.AsSpan(2), out lanes) && lanes is >= 1 and <= 16;
    }

    private static bool TryDecode(string text, out byte[] bytes)
    {
        // PHC usa base64 sin relleno
        var padded = text.PadRight(text.Length + ((4 - (text.Length % 4)) % 4), '=');
        var buffer = new byte[padded.Length];
        if (Convert.TryFromBase64String(padded, buffer, out var written))
        {
            bytes = buffer[..written];
            return true;
        }

        bytes = [];
        return false;
    }

    // PHC usa base64 sin relleno
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');
}
