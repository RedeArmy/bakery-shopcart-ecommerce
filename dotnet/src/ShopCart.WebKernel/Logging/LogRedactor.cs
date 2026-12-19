// cspell:ignore accesstoken apikey challengetoken connectionstring dbapppassword jwtaccesssecret jwtaccesssecretprevious jwtrefreshpepper mfaencryptionkey passwordhash recoverycode recoverycodes recurrentesecretkey recurrentewebhooksecret refreshtoken secretkey setcookie svixsignature xpublickey xsecretkey
using System.Text.RegularExpressions;

namespace ShopCart.WebKernel.Logging;

/// <summary>
/// La lista de lo que no debe escribirse en el registro y la forma de quitarlo. Es la misma lista que redacta el registro de Express
/// (<c>backend/src/platform/logging</c>: cabeceras de autorización, cookies, claves y firma de Recurrente, contraseñas y tokens) más lo que
/// solo existe aquí: el desafío y el secreto del segundo factor y las claves de configuración. Quita el valor y deja el nombre, para que se
/// vea que había un dato y cuál era: <c>Authorization: [REDACTED]</c>.
/// </summary>
public static partial class LogRedactor
{
    public const string Mask = "[REDACTED]";

    /// <summary>
    /// Nombres cuyo valor nunca se escribe, sin distinguir mayúsculas ni separadores (<c>refresh_token</c>, <c>RefreshToken</c> y
    /// <c>refresh-token</c> son el mismo). Se aplican a las propiedades de un mensaje estructurado y, en forma <c>nombre=valor</c> o
    /// <c>nombre: valor</c>, al texto.
    /// </summary>
    public static readonly IReadOnlySet<string> SensitiveNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "authorization",
        "cookie",
        "setcookie",
        "xsecretkey",
        "xpublickey",
        "svixsignature",
        "password",
        "passwordhash",
        "pwd",
        "refreshtoken",
        "accesstoken",
        "challengetoken",
        "token",
        "secret",
        "secretkey",
        "apikey",
        "recoverycode",
        "recoverycodes",
        "connectionstring",
        "jwtaccesssecret",
        "jwtaccesssecretprevious",
        "jwtrefreshpepper",
        "mfaencryptionkey",
        "dbapppassword",
        "recurrentesecretkey",
        "recurrentewebhooksecret",
    };

    private const int TimeoutMilliseconds = 250;

    // Las cabeceras que llevan credenciales, en el formato "Nombre: valor" de un volcado de solicitud
    [GeneratedRegex(@"\b(Authorization|Cookie|Set-Cookie|X-Secret-Key|X-Public-Key|Svix-Signature)\s*:\s*[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex CredentialHeader();

    // "Bearer <token>" y "Basic <credencial>" donde aparezcan
    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9._~+/=-]{8,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex Scheme();

    // Un token firmado (tres segmentos base64url que empiezan por la cabecera de un JWT)
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex SignedToken();

    // nombre=valor, nombre: valor o "nombre":"valor" (JSON), con el nombre separado por _ o - (jwt_access_secret) y el valor entre comillas o hasta un separador
    [GeneratedRegex(@"(?<name>[A-Za-z][A-Za-z0-9]*(?:[_-][A-Za-z0-9]+)*)(?<sep>""?\s*[=:]\s*)(?<value>(?!\[REDACTED\])(?:""[^""]*""|'[^']*'|[^\s;,&""'}\]]+))", RegexOptions.CultureInvariant, TimeoutMilliseconds)]
    private static partial Regex NamedValue();

    /// <summary>Un nombre sin separadores ni mayúsculas, para compararlo con la lista: <c>Refresh_Token</c> pasa a <c>refreshtoken</c>.</summary>
    public static string Normalise(string name) =>
        string.Create(name.Length, name, static (span, source) =>
        {
            var length = 0;
            foreach (var character in source)
            {
                if (char.IsLetterOrDigit(character))
                {
                    span[length++] = char.ToLowerInvariant(character);
                }
            }

            span[length..].Clear();
        }).TrimEnd('\0');

    public static bool IsSensitive(string name) => SensitiveNames.Contains(Normalise(name));

    /// <summary>
    /// El texto sin credenciales. <paramref name="properties"/> son las propiedades del mensaje estructurado, si las hay: el valor de una
    /// propiedad sensible se quita del texto aunque en él no tenga la forma <c>nombre=valor</c> (<c>"Token {Token}"</c>).
    /// </summary>
    public static string Redact(string text, IEnumerable<KeyValuePair<string, object?>>? properties = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var result = text;
        if (properties is not null)
        {
            foreach (var (name, value) in properties)
            {
                if (IsSensitive(name) && value?.ToString() is { Length: >= 3 } sensitive)
                {
                    result = result.Replace(sensitive, Mask, StringComparison.Ordinal);
                }
            }
        }

        try
        {
            result = CredentialHeader().Replace(result, match => $"{match.Groups[1].Value}: {Mask}");
            result = Scheme().Replace(result, match => $"{match.Groups[1].Value} {Mask}");
            result = SignedToken().Replace(result, Mask);
            return NamedValue().Replace(result, match => IsSensitive(match.Groups["name"].Value) ? $"{match.Groups["name"].Value}{match.Groups["sep"].Value}{Mask}" : match.Value);
        }
        catch (RegexMatchTimeoutException)
        {
            // Un texto que no se puede revisar a tiempo no se escribe: es preferible perder el mensaje a filtrar una credencial
            return Mask;
        }
    }
}
