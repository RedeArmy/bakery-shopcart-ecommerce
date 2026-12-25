// cspell:ignore HMACSHA
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Validación del token de acceso con las mismas reglas que <c>createTokenService</c> de Express: JWT firmado con HS256 y solo con ese
/// algoritmo, emisor <c>shopcart</c>, sin audiencia, caducidad obligatoria y sin holgura de reloj, <c>sub</c> con el IDUser entero y
/// <c>role</c> uno de los tres roles. Cualquier otro caso es un 401, sin distinguir la causa. Las respuestas llevan el cuerpo de error
/// del contrato, que es el que lee el frontend.
/// </summary>
public static partial class AccessTokenAuthentication
{
    private const string Issuer = "shopcart";

    [GeneratedRegex(@"^Bearer\s+(\S+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerHeader();

    /// <summary>El secreto se resuelve al arrancar (no al construir el Host) y un valor ausente o corto impide el arranque, como en Express.</summary>
    public static IServiceCollection AddAccessTokenAuthentication(this IServiceCollection services)
    {
        services.AddOptions<AccessTokenSettings>()
            .Configure<IConfiguration>((settings, configuration) =>
            {
                settings.Secret = AccessTokenSettings.Read(configuration) ?? string.Empty;
                settings.Minutes = AccessTokenSettings.ReadMinutes(configuration);
                settings.PreviousSecret = AccessTokenSettings.ReadPrevious(configuration);
            })
            .Validate(
                settings => settings.Secret.Length >= AccessTokenSettings.MinimumSecretLength,
                $"JWT_ACCESS_SECRET must be set and have at least {AccessTokenSettings.MinimumSecretLength} characters.")
            .Validate(
                settings => string.IsNullOrEmpty(settings.PreviousSecret)
                    || (settings.PreviousSecret.Length >= AccessTokenSettings.MinimumSecretLength && settings.PreviousSecret != settings.Secret),
                $"JWT_ACCESS_SECRET_PREVIOUS, when set, must have at least {AccessTokenSettings.MinimumSecretLength} characters and differ from JWT_ACCESS_SECRET.")
            .ValidateOnStart();

        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<AccessTokenSettings>>().Value;
            return new AccessKeys(settings.Secret, settings.PreviousSecret);
        });
        services.AddSingleton<AccessTokenIssuer>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddSingleton<IConfigureOptions<JwtBearerOptions>, ConfigureAccessToken>();
        services.AddAuthorization();
        return services;
    }

    // El personal ve datos de otros y una escritura cambia algo: ahí se consulta la cuenta. Las lecturas de un cliente son de lo suyo y
    // siguen sin tocar la base de datos hasta que el token vence
    private static bool NeedsCurrentAccount(string role, string method) =>
        role != AccessRoles.Customer || !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));

    // Un token sin «ver» (emitido antes de existir la versión) vale como versión 0, la de una cuenta que nunca se revocó
    private static int VersionOf(ClaimsPrincipal principal)
    {
        if (principal.FindFirstValue("ver") is not { } text)
        {
            return 0;
        }

        // Una versión ilegible no coincide con la de ninguna cuenta
        return int.TryParse(text, out var version) ? version : -1;
    }

    private static string? TokenOf(string header)
    {
        if (header.Length == 0)
        {
            return null;
        }

        var match = BearerHeader().Match(header);
        return match.Success ? match.Groups[1].Value : "invalid";
    }

    /// <summary>Exige un token válido y que su rol sea uno de los indicados: 401 si falta o no vale, 403 si el rol no alcanza.</summary>
    public static TBuilder RequireRoles<TBuilder>(this TBuilder builder, params string[] roles)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy.RequireAuthenticatedUser().RequireRole(roles));

    private sealed class ConfigureAccessToken(AccessKeys keys) : IConfigureNamedOptions<JwtBearerOptions>
    {
        public void Configure(string? name, JwtBearerOptions options)
        {
            if (name != JwtBearerDefaults.AuthenticationScheme)
            {
                return;
            }

            options.MapInboundClaims = false;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                IssuerSigningKey = new SymmetricSecurityKey(keys.Current.Secret),
                SignatureValidator = (token, _) => ValidateSignature(token, keys),
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                ValidateIssuer = true,
                ValidIssuer = Issuer,
                ValidateAudience = false,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.Zero,
                NameClaimType = "sub",
                RoleClaimType = "role",
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    // La misma forma que acepta Express: "Bearer" y un único token; cualquier otra cosa con cabecera es un token inválido
                    var header = context.Request.Headers.Authorization.ToString();
                    context.Token = TokenOf(header);
                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    var subject = context.Principal?.FindFirstValue("sub");
                    var role = context.Principal?.FindFirstValue("role");
                    if (!int.TryParse(subject, out var userId) || role is null || !AccessRoles.All.Contains(role))
                    {
                        context.Fail("The claims are not the ones of an access token.");
                        return;
                    }

                    var http = context.HttpContext;
                    if (NeedsCurrentAccount(role, http.Request.Method)
                        && !await http.RequestServices.GetRequiredService<IAccessTokenState>()
                            .IsCurrentAsync(userId, VersionOf(context.Principal!)))
                    {
                        context.Fail("The token was revoked.");
                    }
                },
                OnChallenge = context =>
                {
                    context.HandleResponse();
                    // Sin cabecera, hace falta autenticarse; con cabecera, el token no sirve (inválido, vencido o mal formado)
                    var result = context.Request.Headers.ContainsKey("Authorization")
                        ? ApiResults.TokenInvalid(context.HttpContext)
                        : ApiResults.Unauthenticated(context.HttpContext);
                    return result.ExecuteAsync(context.HttpContext);
                },
                OnForbidden = context => ApiResults.Forbidden(context.HttpContext).ExecuteAsync(context.HttpContext),
            };
        }

        public void Configure(JwtBearerOptions options) => Configure(JwtBearerDefaults.AuthenticationScheme, options);

        /// <summary>
        /// Verifica la firma HS256 a mano porque la biblioteca exige claves de al menos 256 bits y Express acepta secretos de 24 caracteres
        /// o más (el que genera <c>npm run up</c> tiene 28, 224 bits): si .NET los rechazara, ningún token de Express valdría. El algoritmo
        /// queda fijado a HS256 (un token sin firma o con otro algoritmo no pasa) y la comparación es de tiempo constante.
        /// </summary>
        private static JsonWebToken ValidateSignature(string token, AccessKeys keys)
        {
            var jwt = new JsonWebToken(token);
            if (jwt.Alg != SecurityAlgorithms.HmacSha256 || string.IsNullOrEmpty(jwt.EncodedSignature))
            {
                throw new SecurityTokenInvalidAlgorithmException("The token is not signed with HS256.");
            }

            byte[] actual;
            try
            {
                actual = Base64UrlEncoder.DecodeBytes(jwt.EncodedSignature);
            }
            catch (FormatException)
            {
                throw new SecurityTokenInvalidSignatureException("The signature is not valid base64url.");
            }

            // El kid dice con qué llave se firmó; si no lleva (token anterior a la rotación) se prueban las configuradas
            var signingInput = Encoding.ASCII.GetBytes($"{jwt.EncodedHeader}.{jwt.EncodedPayload}");
            var signer = keys.Candidates(jwt.Kid)
                .FirstOrDefault(key => CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key.Secret, signingInput), actual))
                ?? throw new SecurityTokenInvalidSignatureException("The signature does not match any access key.");

            // La biblioteca comprueba después la clave con la que se firmó; sin esto la daría por ausente
            jwt.SigningKey = new SymmetricSecurityKey(signer.Secret);
            return jwt;
        }
    }
}
