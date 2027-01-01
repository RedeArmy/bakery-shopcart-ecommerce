using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SignIn;

public sealed record SignInCommand(string Email, string Password);

/// <summary>O la sesión ya abierta, o el segundo paso que falta: nunca las dos cosas.</summary>
public sealed record SignInOutcome(SessionResponse? Session, SecondFactorChallenge? Challenge);

/// <summary>
/// Casos del inicio de sesión: una contraseña incorrecta o una cuenta bloqueada son resultados esperados del negocio, no fallos del
/// sistema. El mismo 401 responde a una contraseña incorrecta y a un correo desconocido, para no revelar qué correos están registrados.
/// Con la contraseña bien, el personal no recibe sesión: recibe el desafío del segundo factor (escribir un código si ya lo activó, o
/// activarlo si aún no y el entorno lo exige). Los clientes no tienen segundo factor.
/// </summary>
internal sealed class SignInHandler(
    SessionStore store,
    SecondFactorStore factors,
    SecondFactorAccess secondFactor,
    IOptions<SecondFactorSettings> secondFactorSettings,
    RefreshTokens refreshTokens,
    SessionIssuer sessions,
    HashingGate hashing,
    IClock clock) : ICommandHandler<SignInCommand, SignInOutcome>
{
    // Se calcula una vez, fuera del cupo (un rechazo quedaría guardado para siempre), y sirve para gastar el mismo tiempo cuando el correo no existe (evita enumerar cuentas por latencia)
    private static readonly Lazy<Task<string>> DecoyHash = new(() => Argon2idPasswordHasher.HashAsync("decoy-password-for-timing"));

    public async Task<Result<SignInOutcome>> HandleAsync(SignInCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var account = await store.FindCredentialsAsync(command.Email, cancellationToken);
        if (account is null)
        {
            var decoy = await DecoyHash.Value;
            await hashing.RunAsync(() => Argon2idPasswordHasher.VerifyAsync(decoy, command.Password), cancellationToken);
            return Result.Failure<SignInOutcome>(SignInRules.InvalidCredentials);
        }

        // Una cuenta bloqueada no prueba contraseñas: cada intento extra solo ayudaría a quien adivina
        if (account.LockedUntil > now)
        {
            return Result.Failure<SignInOutcome>(SignInRules.AccountLocked(ApiDates.Instant(account.LockedUntil.Value)));
        }

        if (!await hashing.RunAsync(() => Argon2idPasswordHasher.VerifyAsync(account.PasswordHash, command.Password), cancellationToken))
        {
            await store.RecordFailedAttemptAsync(command.Email, now, cancellationToken);
            return Result.Failure<SignInOutcome>(SignInRules.InvalidCredentials);
        }

        if (!account.IsActive)
        {
            return Result.Failure<SignInOutcome>(SignInRules.AccountDisabled);
        }

        if (StaffRoles.Includes(account.RoleName))
        {
            var factor = await factors.FindAsync(account.Id, cancellationToken);
            if (factor is { ConfirmedAt: not null })
            {
                return Result.Success(new SignInOutcome(null, secondFactor.Challenge(SecondFactorChallenge.Verify, account.Id)));
            }

            if (secondFactorSettings.Value.RequiredForStaff)
            {
                return Result.Success(new SignInOutcome(null, secondFactor.Challenge(SecondFactorChallenge.Enrol, account.Id)));
            }
        }

        var refresh = refreshTokens.Issue(now);
        var opened = await store.InTransactionAsync(token => store.OpenSessionAsync(account.Id, refresh, now, token), cancellationToken);
        if (!opened)
        {
            return Result.Failure<SignInOutcome>(SignInRules.LockedOrDisabled);
        }

        var profile = new ProfileRow(account.Id, account.RoleName, account.Email, account.FullName, account.Phone, account.IsActive, IsGuest: false, account.TokenVersion, account.EmailVerified);
        return Result.Success(new SignInOutcome(sessions.Build(profile, refresh.Token), null));
    }
}

internal static class SignInEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/login", async (
                HttpContext context,
                ICommandHandler<SignInCommand, SignInOutcome> handler,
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

                if (result.Value.Challenge is { } challenge)
                {
                    return Results.Json(challenge, statusCode: StatusCodes.Status202Accepted);
                }

                SessionHttp.SetCookie(context, result.Value.Session!.RefreshToken);
                return Results.Ok(result.Value.Session);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("login")
            .WithTags("Authentication")
            .WithSummary("Sign in")
            .Produces<SessionResponse>()
            .Produces<SecondFactorChallenge>(StatusCodes.Status202Accepted)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
}
