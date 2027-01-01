using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features;

/// <summary>El perfil de una cuenta, como lo publica el contrato (<c>UserProfile</c> en openapi.yaml).</summary>
public sealed record UserProfileResponse(int IdUser, string Role, string Email, string FullName, string? Phone, bool IsActive, bool IsGuest, bool EmailVerified);

/// <summary>Una sesión abierta (<c>Session</c> en openapi.yaml). El token de refresco también viaja en la cookie.</summary>
public sealed record SessionResponse(string AccessToken, string RefreshToken, int ExpiresIn, UserProfileResponse User);

/// <summary>Los topes de la puerta de entrada de la autenticación (docs/api/conventions.md): por dirección, porque aún no hay cuenta.</summary>
internal static class AuthenticationLimits
{
    /// <summary>El inicio de sesión y el alta comparten el contador: quien prueba contraseñas no gana intentos registrándose.</summary>
    public static readonly RateLimitPolicy Attempts = new("authentication", 5, TimeSpan.FromMinutes(1), Shared: true);

    public static readonly RateLimitPolicy Refresh = new("refresh", 20, TimeSpan.FromMinutes(1));
}

/// <summary>Arma la respuesta de una sesión a partir del perfil y del token de refresco recién emitido.</summary>
internal sealed class SessionIssuer(AccessTokenIssuer access)
{
    public SessionResponse Build(ProfileRow account, string refreshToken) =>
        new(access.Issue(account.Id, account.RoleName, account.TokenVersion), refreshToken, access.ExpiresInSeconds, Profile(account));

    public static UserProfileResponse Profile(ProfileRow account) =>
        new(account.Id, account.RoleName, account.Email, account.FullName, account.Phone, account.IsActive, account.IsGuest, account.EmailVerified);
}

/// <summary>Lo que comparten los endpoints de la sesión: la cookie del token de refresco y cómo se responde un fallo.</summary>
internal static class SessionHttp
{
    /// <summary>La cookie solo viaja a las rutas de autenticación: el resto de la API nunca la recibe (ADR-0026).</summary>
    public const string CookieName = "refreshToken";

    private const string CookiePath = "/api/v1/auth";

    // Secure depende del despliegue (solo con https, como en Express): por http el navegador descartaría la cookie y nadie podría entrar en local
#pragma warning disable S2092
    public static void SetCookie(HttpContext context, string token)
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<SessionSettings>>().Value;
        var lifetime = TimeSpan.FromDays(settings.RefreshDays);
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = settings.SecureCookie,
            Path = CookiePath,
            MaxAge = lifetime,
            Expires = DateTimeOffset.UtcNow + lifetime,
        });
    }

    public static void ClearCookie(HttpContext context)
    {
        var settings = context.RequestServices.GetRequiredService<IOptions<SessionSettings>>().Value;
        context.Response.Cookies.Delete(CookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = settings.SecureCookie,
            Path = CookiePath,
        });
    }
#pragma warning restore S2092

    /// <summary>
    /// El token que presenta el cliente: el del cuerpo gana a la cookie, porque la cookie viaja sola (un cliente con jar de cookies reenvía la
    /// última) y quien manda un token en el cuerpo lo hace a propósito. El navegador nunca manda cuerpo, así que siempre usa la cookie.
    /// </summary>
    public static async Task<(string? Token, IResult? Failure)> ReadPresentedAsync(HttpContext context, CancellationToken cancellationToken)
    {
        string? token = context.Request.Cookies[CookieName];
        if (context.Request.HasJsonContentType())
        {
            using var reader = new StreamReader(context.Request.Body);
            var text = await reader.ReadToEndAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var document = JsonDocument.Parse(text);
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("refreshToken", out var presented)
                        && presented.ValueKind != JsonValueKind.Null)
                    {
                        if (presented.ValueKind != JsonValueKind.String)
                        {
                            return (null, ApiResults.ValidationFailed(context, [new ValidationIssue("refreshToken", "Expected string")]));
                        }

                        token = presented.GetString();
                    }
                }
                catch (JsonException)
                {
                    return (null, ApiResults.InvalidJson(context));
                }
            }
        }

        if (token is not null && token.Length is < 20 or > 200)
        {
            return (null, ApiResults.ValidationFailed(context, [new ValidationIssue("refreshToken", "refreshToken must have between 20 and 200 characters")]));
        }

        return (token, null);
    }

    public static IResult Failed(HttpContext context, DomainError error)
    {
        var status = error.Code switch
        {
            "INVALID_CREDENTIALS" or "REFRESH_TOKEN_INVALID" or "REFRESH_TOKEN_REUSED" or "CHALLENGE_INVALID" or "SECOND_FACTOR_INVALID" => StatusCodes.Status401Unauthorized,
            "ACCOUNT_DISABLED" => StatusCodes.Status403Forbidden,
            "NOT_FOUND" => StatusCodes.Status404NotFound,
            "EMAIL_BELONGS_TO_ACCOUNT" or "SECOND_FACTOR_ALREADY_ENROLLED" or "SECOND_FACTOR_NOT_ENROLLED" or "SECOND_FACTOR_NOT_STARTED" => StatusCodes.Status409Conflict,
            "ACCOUNT_LOCKED" => StatusCodes.Status423Locked,
            _ => StatusCodes.Status422UnprocessableEntity,
        };
        return ApiResults.Failure(context, status, error.Code, error.Message, error.Details);
    }
}
