using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SignIn;

public sealed record SignInCommand(string Email, string Password);

/// <summary>
/// Casos del inicio de sesión: una contraseña incorrecta o una cuenta bloqueada son resultados esperados del negocio, no fallos del
/// sistema. El mismo 401 responde a una contraseña incorrecta y a un correo desconocido, para no revelar qué correos están registrados.
/// </summary>
internal sealed class SignInHandler(SessionStore store, RefreshTokens refreshTokens, SessionIssuer sessions, IClock clock)
    : ICommandHandler<SignInCommand, SessionResponse>
{
    // Se calcula una vez y sirve para gastar el mismo tiempo cuando el correo no existe (evita enumerar cuentas por latencia)
    private static readonly Lazy<Task<string>> DecoyHash = new(() => Argon2idPasswordHasher.HashAsync("decoy-password-for-timing"));

    public async Task<Result<SessionResponse>> HandleAsync(SignInCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var account = await store.FindCredentialsAsync(command.Email, cancellationToken);
        if (account is null)
        {
            await Argon2idPasswordHasher.VerifyAsync(await DecoyHash.Value, command.Password);
            return Result.Failure<SessionResponse>(SignInRules.InvalidCredentials);
        }

        // Una cuenta bloqueada no prueba contraseñas: cada intento extra solo ayudaría a quien adivina
        if (account.LockedUntil > now)
        {
            return Result.Failure<SessionResponse>(SignInRules.AccountLocked(ApiDates.Instant(account.LockedUntil.Value)));
        }

        if (!await Argon2idPasswordHasher.VerifyAsync(account.PasswordHash, command.Password))
        {
            await store.RecordFailedAttemptAsync(command.Email, now, cancellationToken);
            return Result.Failure<SessionResponse>(SignInRules.InvalidCredentials);
        }

        if (!account.IsActive)
        {
            return Result.Failure<SessionResponse>(SignInRules.AccountDisabled);
        }

        var refresh = refreshTokens.Issue(now);
        var opened = await store.InTransactionAsync(token => store.OpenSessionAsync(account.Id, refresh, now, token), cancellationToken);
        if (!opened)
        {
            return Result.Failure<SessionResponse>(SignInRules.LockedOrDisabled);
        }

        var profile = new ProfileRow(account.Id, account.RoleName, account.Email, account.FullName, account.Phone, account.IsActive, IsGuest: false);
        return Result.Success(sessions.Build(profile, refresh.Token));
    }
}

internal static class SignInEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/login", async (
                HttpContext context,
                ICommandHandler<SignInCommand, SessionResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var email = AccountFormats.ReadEmail(body);
                var password = body.RequiredSecret("password", 1, 128);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new SignInCommand(email, password), cancellationToken);
                if (!result.IsSuccess)
                {
                    return SessionHttp.Failed(context, result.Error);
                }

                SessionHttp.SetCookie(context, result.Value.RefreshToken);
                return Results.Ok(result.Value);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("login")
            .WithTags("Authentication")
            .WithSummary("Sign in")
            .Produces<SessionResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
