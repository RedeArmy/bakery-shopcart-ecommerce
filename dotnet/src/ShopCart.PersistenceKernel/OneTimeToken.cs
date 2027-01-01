using System.Security.Cryptography;
using System.Text;

namespace ShopCart.PersistenceKernel;

/// <summary>
/// El valor de un solo uso de un enlace enviado por correo: 32 bytes aleatorios, de los que la base solo guarda el SHA-256 (con esa
/// entropía no hace falta pepper ni un resumen lento).
/// </summary>
public static class OneTimeToken
{
    public const string PasswordReset = "PasswordReset";
    public const string EmailVerification = "EmailVerification";

    public static string Create() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
