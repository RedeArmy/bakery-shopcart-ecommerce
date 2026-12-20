using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Pregunta a Have I Been Pwned si una contraseña apareció en una filtración, sin enviarla (ADR-0040): del resumen SHA-1 salen
/// solo los cinco primeros caracteres y el servicio devuelve todos los finales que comparten ese comienzo; la comparación se hace aquí.
/// Si el servicio no responde, la contraseña se acepta: que un tercero caiga no puede dejar la tienda sin altas.
/// </summary>
internal sealed partial class BreachedPasswords(HttpClient client, IConfiguration configuration, ILogger<BreachedPasswords> logger)
{
    public const string SettingName = "BREACHED_PASSWORD_CHECK";
    public static readonly Uri ServiceAddress = new("https://api.pwnedpasswords.com/");

    public async Task<bool> ContainsAsync(string password, CancellationToken cancellationToken)
    {
        if (string.Equals(configuration[SettingName]?.Trim(), "off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // SHA-1 lo exige el protocolo del servicio; no protege nada aquí: las contraseñas se guardan con Argon2id
#pragma warning disable CA5350, S4790
        var digest = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));
#pragma warning restore CA5350, S4790
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"range/{digest[..5]}");
            // El servicio rellena la respuesta con finales falsos (con cero apariciones): el tamaño no delata el prefijo
            request.Headers.Add("Add-Padding", "true");
            using var response = await client.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return Lists(await response.Content.ReadAsStringAsync(cancellationToken), digest[5..]);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            Unavailable(exception.GetType().Name);
            return false;
        }
    }

    /// <summary>Cada línea es <c>FINAL:APARICIONES</c>; una con cero apariciones es relleno.</summary>
    private static bool Lists(string body, string suffix) =>
        body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(':'))
            .Any(parts => parts.Length == 2 && parts[0].Equals(suffix, StringComparison.OrdinalIgnoreCase) && parts[1] != "0");

    [LoggerMessage(Level = LogLevel.Warning, Message = "The breached password check is unavailable ({Error}); the password was accepted without it")]
    private partial void Unavailable(string error);
}
