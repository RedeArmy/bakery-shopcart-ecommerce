// cspell:ignore otpauth
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Identity.Features.SecondFactor;

public sealed record StartEnrolmentCommand(string ChallengeToken);

/// <summary>Lo que necesita la aplicación de autenticación: el secreto para escribirlo y la dirección que contiene el código QR.</summary>
public sealed record SecondFactorSetup(string Secret, string ProvisioningUri);

/// <summary>
/// El primer paso de la activación: entrega un secreto nuevo. Lo guarda cifrado y sin confirmar; si ya había uno a medias lo reemplaza,
/// pero un factor confirmado no se toca: quien solo conoce la contraseña no puede cambiarlo por el suyo.
/// </summary>
internal sealed class StartEnrolmentHandler(SecondFactorAccess access, SecondFactorStore factors, SecondFactorKeys keys, IClock clock)
    : ICommandHandler<StartEnrolmentCommand, SecondFactorSetup>
{
    private const string Issuer = "Luca's Bakery";

    public async Task<Result<SecondFactorSetup>> HandleAsync(StartEnrolmentCommand command, CancellationToken cancellationToken)
    {
        var resolved = await access.ResolveAsync(command.ChallengeToken, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return Result.Failure<SecondFactorSetup>(resolved.Error);
        }

        var secret = RandomNumberGenerator.GetBytes(Totp.SecretBytes);
        if (!await factors.StartAsync(resolved.Value.Id, keys.Encrypt(secret), clock.UtcNow.UtcDateTime, cancellationToken))
        {
            return Result.Failure<SecondFactorSetup>(SecondFactorRules.AlreadyEnrolled);
        }

        var encoded = Base32.Encode(secret);
        return Result.Success(new SecondFactorSetup(encoded, Totp.ProvisioningUri(Issuer, resolved.Value.Email, encoded)));
    }
}

public sealed record ConfirmEnrolmentCommand(string ChallengeToken, string Code);

/// <summary>Los códigos de recuperación, que solo se muestran esta vez, y la sesión ya abierta.</summary>
public sealed record SecondFactorEnrolment(IReadOnlyList<string> RecoveryCodes, SessionResponse Session);

/// <summary>
/// El segundo paso de la activación: un código correcto de la aplicación demuestra que el secreto se guardó bien. Confirma el factor,
/// guarda los resúmenes de los códigos de recuperación, anota la activación y abre la sesión en una sola transacción: si la cuenta se
/// bloquea o se desactiva a mitad de camino no queda un factor activado cuyos códigos nadie llegó a ver.
/// </summary>
internal sealed class ConfirmEnrolmentHandler(
    SecondFactorAccess access,
    SecondFactorStore factors,
    SecondFactorKeys keys,
    SessionStore sessions,
    RefreshTokens refreshTokens,
    SessionIssuer issuer,
    IClock clock) : ICommandHandler<ConfirmEnrolmentCommand, SecondFactorEnrolment>
{
    public async Task<Result<SecondFactorEnrolment>> HandleAsync(ConfirmEnrolmentCommand command, CancellationToken cancellationToken)
    {
        var resolved = await access.ResolveAsync(command.ChallengeToken, cancellationToken);
        if (!resolved.IsSuccess)
        {
            return Result.Failure<SecondFactorEnrolment>(resolved.Error);
        }

        var account = resolved.Value;
        var pending = await factors.FindAsync(account.Id, cancellationToken);
        if (pending is null)
        {
            return Result.Failure<SecondFactorEnrolment>(SecondFactorRules.NotStarted);
        }

        if (pending.ConfirmedAt is not null)
        {
            return Result.Failure<SecondFactorEnrolment>(SecondFactorRules.AlreadyEnrolled);
        }

        var now = clock.UtcNow.UtcDateTime;
        var normalised = SecondFactorStore.Normalise(command.Code);
        var step = Totp.LooksLikeCode(normalised) ? Totp.Match(keys.Decrypt(pending.Secret), normalised, Totp.StepOf(now)) : null;
        if (step is null)
        {
            await sessions.RecordFailedAttemptAsync(account.Email, now, cancellationToken);
            return Result.Failure<SecondFactorEnrolment>(SecondFactorRules.CodeInvalid);
        }

        var codes = SecondFactorStore.NewRecoveryCodes(SecondFactorRules.RecoveryCodeCount);
        var refresh = refreshTokens.Issue(now);
        var outcome = await sessions.InTransactionUnlessAsync<DomainError?>(async token =>
        {
            if (!await factors.ConfirmAsync(account.Id, step.Value, now, token))
            {
                return (SecondFactorRules.AlreadyEnrolled, false);
            }

            await factors.SaveRecoveryCodesAsync(account.Id, codes.Select(code => keys.HashRecoveryCode(SecondFactorStore.Normalise(code))), token);
            if (!await sessions.OpenSessionAsync(account.Id, refresh, now, token))
            {
                return (SignInRules.LockedOrDisabled, false);
            }

            factors.RecordEnrolment(account.Id);
            return (null, true);
        }, cancellationToken);
        if (outcome is not null)
        {
            return Result.Failure<SecondFactorEnrolment>(outcome);
        }

        var profile = new ProfileRow(account.Id, account.RoleName, account.Email, account.FullName, account.Phone, account.IsActive, IsGuest: false, account.TokenVersion, account.EmailVerified);
        return Result.Success(new SecondFactorEnrolment(codes, issuer.Build(profile, refresh.Token)));
    }
}

internal static class EnrolSecondFactorEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/second-factor/enrolment", async (
                HttpContext context,
                ICommandHandler<StartEnrolmentCommand, SecondFactorSetup> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var challenge = body.RequiredSecret("challengeToken", 20, 300);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new StartEnrolmentCommand(challenge), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : SessionHttp.Failed(context, result.Error);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("startSecondFactorEnrolment")
            .WithTags("Authentication")
            .WithSummary("Get a secret to set up the second factor")
            .Produces<SecondFactorSetup>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);

        group.MapPost("/second-factor/enrolment/confirm", async (
                HttpContext context,
                ICommandHandler<ConfirmEnrolmentCommand, SecondFactorEnrolment> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var challenge = body.RequiredSecret("challengeToken", 20, 300);
                var code = body.RequiredSecret("code", 6, 20);
                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new ConfirmEnrolmentCommand(challenge, code), cancellationToken);
                if (!result.IsSuccess)
                {
                    return SessionHttp.Failed(context, result.Error);
                }

                SessionHttp.SetCookie(context, result.Value.Session.RefreshToken);
                return Results.Ok(result.Value);
            })
            .RequireRateLimit(AuthenticationLimits.Attempts)
            .WithName("confirmSecondFactorEnrolment")
            .WithTags("Authentication")
            .WithSummary("Confirm the second factor and sign in")
            .Produces<SecondFactorEnrolment>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorBody>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorBody>(StatusCodes.Status423Locked)
            .Produces<ApiErrorBody>(StatusCodes.Status429TooManyRequests);
    }
}
