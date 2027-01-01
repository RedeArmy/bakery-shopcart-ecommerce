using System.Security.Cryptography;
using System.Text;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Quién está delante de la API (ADR-0048). Sin <c>EDGE_PROXY_SECRET</c>, nginx: él limita, pone las cabeceras y dice quién es el
/// cliente. Con él, un proxy ajeno que demuestra serlo con ese secreto, y la API hace las tareas del borde.
/// </summary>
internal sealed class EdgeSettings
{
    public const string SecretSetting = "EDGE_PROXY_SECRET";

    private const int MinimumLength = 32;

    private readonly byte[]? _secret;

    private EdgeSettings(byte[]? secret) => _secret = secret;

    public bool Enabled => _secret is not null;

    public static EdgeSettings From(IConfiguration configuration)
    {
        var secret = configuration[SecretSetting];
        if (string.IsNullOrEmpty(secret))
        {
            return new EdgeSettings(null);
        }

        if (secret.Length < MinimumLength || secret.AsSpan().ContainsAnyInRange('\0', ' '))
        {
            throw new InvalidOperationException($"{SecretSetting} must have at least {MinimumLength} characters and no spaces.");
        }

        return new EdgeSettings(Digest(secret));
    }

    // Se comparan resúmenes de igual longitud en tiempo constante: ni la longitud ni el primer byte distinto se adivinan por la demora
    public bool Accepts(string presented) => _secret is not null && CryptographicOperations.FixedTimeEquals(_secret, Digest(presented));

    private static byte[] Digest(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
}
