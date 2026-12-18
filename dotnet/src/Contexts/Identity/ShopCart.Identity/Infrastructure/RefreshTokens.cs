// cspell:ignore HMACSHA
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace ShopCart.Identity.Infrastructure;

/// <summary>Un token de refresco recién emitido: el valor que recibe el cliente, lo único que se guarda y hasta cuándo sirve.</summary>
internal sealed record IssuedRefreshToken(string Token, string Hash, DateTime ExpiresAt);

/// <summary>
/// El token de refresco como lo emitía Express: 48 bytes aleatorios en base64url, y de él solo se guarda el HMAC-SHA256 con el pepper
/// en hexadecimal, para que un volcado de la tabla no sirva para iniciar sesión.
/// </summary>
internal sealed class RefreshTokens(IOptions<SessionSettings> settings)
{
    public IssuedRefreshToken Issue(DateTime now)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return new IssuedRefreshToken(token, Hash(token), now.AddDays(settings.Value.RefreshDays));
    }

    public string Hash(string token) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.Value.Pepper), Encoding.UTF8.GetBytes(token)));
}
