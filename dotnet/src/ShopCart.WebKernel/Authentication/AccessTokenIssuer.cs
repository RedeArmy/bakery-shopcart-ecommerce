// cspell:ignore HMACSHA
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using ShopCart.SharedKernel;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Emite el token de acceso con la forma que ya emitía Express (<c>createTokenService</c>): JWT HS256 sin otro dato en la cabecera,
/// con <c>role</c>, <c>sub</c> (el IDUser), <c>iss</c> <c>shopcart</c>, <c>iat</c> y <c>exp</c>. Se firma a mano, igual que se valida,
/// porque la biblioteca exige claves de 256 bits y Express acepta secretos de 24 caracteres o más: mientras los dos backends conviven,
/// un token de uno debe valer en el otro.
/// </summary>
public sealed class AccessTokenIssuer(IOptions<AccessTokenSettings> settings, IClock clock)
{
    private const string Issuer = "shopcart";

    private static readonly byte[] Header = Encoding.ASCII.GetBytes("""{"alg":"HS256"}""");

    /// <summary>Segundos de vida del token, que el cliente usa para programar la renovación.</summary>
    public int ExpiresInSeconds => settings.Value.Minutes * 60;

    public string Issue(int userId, string role)
    {
        var issuedAt = clock.UtcNow.ToUnixTimeSeconds();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["role"] = role,
            ["sub"] = userId.ToString(CultureInfo.InvariantCulture),
            ["iss"] = Issuer,
            ["iat"] = issuedAt,
            ["exp"] = issuedAt + ExpiresInSeconds,
        });
        var signingInput = $"{Base64Url(Header)}.{Base64Url(payload)}";
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.Value.Secret), Encoding.ASCII.GetBytes(signingInput));
        return $"{signingInput}.{Base64Url(signature)}";
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
