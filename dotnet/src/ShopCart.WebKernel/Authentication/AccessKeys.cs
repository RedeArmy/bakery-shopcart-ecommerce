using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Las llaves con las que se firma y se verifica el token de acceso. La vigente firma y verifica; la anterior, si hay una, solo verifica:
/// durante una rotación los tokens que ya salieron (15 minutos de vida) siguen valiendo sin cerrar la sesión de nadie. Cada llave tiene un
/// <c>kid</c> derivado de su valor, de modo que el token dice con cuál se firmó y no hace falta probar las dos.
/// </summary>
public sealed class AccessKeys
{
    /// <summary>Ocho caracteres base64url del resumen del secreto con una etiqueta: no permite recuperar el secreto y Express calcula el mismo.</summary>
    public static string KeyId(string secret)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("shopcart:access-key-id:" + secret));
        return Base64UrlEncoder.Encode(digest, 0, 6);
    }

    public AccessKeys(string current, string? previous)
    {
        Current = new AccessKey(KeyId(current), Encoding.UTF8.GetBytes(current));
        Previous = string.IsNullOrEmpty(previous) ? null : new AccessKey(KeyId(previous), Encoding.UTF8.GetBytes(previous));
    }

    public AccessKey Current { get; }

    public AccessKey? Previous { get; }

    /// <summary>
    /// Las llaves que pueden haber firmado un token con ese <c>kid</c>. Con <c>kid</c> es solo la que lo lleva (uno desconocido no tiene
    /// ninguna y el token se rechaza). Sin <c>kid</c>, los tokens que salieron antes de existir la rotación, valen las configuradas.
    /// </summary>
    public IEnumerable<AccessKey> Candidates(string? keyId)
    {
        if (!string.IsNullOrEmpty(keyId))
        {
            if (keyId == Current.Id)
            {
                yield return Current;
            }
            else if (Previous is not null && keyId == Previous.Id)
            {
                yield return Previous;
            }

            yield break;
        }

        yield return Current;
        if (Previous is not null)
        {
            yield return Previous;
        }
    }
}

public sealed record AccessKey(string Id, byte[] Secret);
