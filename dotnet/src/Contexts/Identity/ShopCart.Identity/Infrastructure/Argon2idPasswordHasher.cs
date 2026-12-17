using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Hash argon2id con los parámetros y el formato PHC de <c>@node-rs/argon2</c> (19 MiB, 2 pasadas, 1 carril; recomendación de
/// OWASP): el inicio de sesión sigue en Express y debe poder verificar lo que aquí se guarda.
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

    // PHC usa base64 sin relleno
    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');
}
