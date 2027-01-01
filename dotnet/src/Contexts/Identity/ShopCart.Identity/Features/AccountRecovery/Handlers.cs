using Microsoft.AspNetCore.Http;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Identity.Features.AccountRecovery;

/// <summary>
/// Olvidé mi contraseña, enlace de un solo uso, cambio con la contraseña actual y verificación del correo (TD-42). El segundo factor
/// del personal no cambia: se sigue pidiendo al entrar.
/// </summary>
internal sealed class AccountRecoveryService(
    SessionStore sessions, AccountSecurityStore accounts, RefreshTokens refreshTokens, SessionIssuer issuer,
    BreachedPasswords breached, HashingGate hashing, IClock clock)
{
    // La misma respuesta exista o no la cuenta: no se revela qué correos están registrados
    public async Task ForgotAsync(string email, CancellationToken cancellationToken)
    {
        if (await accounts.FindActiveAccountAsync(email, cancellationToken) is { } user)
        {
            await accounts.EnqueueOnceAsync(OutboxKinds.PasswordResetRequested, user, cancellationToken);
        }
    }

    public Task ResendVerificationAsync(int userId, CancellationToken cancellationToken) =>
        accounts.EnqueueOnceAsync(OutboxKinds.EmailVerificationRequested, userId, cancellationToken);

    public async Task<DomainError?> ResetAsync(string token, string password, CancellationToken cancellationToken)
    {
        if (await breached.ContainsAsync(password, cancellationToken))
        {
            return RegistrationRules.PasswordBreached;
        }

        var hash = await HashAsync(password, cancellationToken);
        var now = clock.UtcNow.UtcDateTime;
        var done = await sessions.InTransactionUnlessAsync(async cancel =>
        {
            if (await accounts.UseTokenAsync(OneTimeToken.PasswordReset, token, now, cancel) is not { } user)
            {
                return (false, false);
            }

            await accounts.SetPasswordAsync(user, hash, now, cancel);
            // Quien recibió el enlace controla ese correo
            await accounts.MarkEmailVerifiedAsync(user, now, cancel);
            return (true, true);
        }, cancellationToken);
        return done ? null : AccountRecoveryRules.InvalidToken;
    }

    /// <summary>Cambia la contraseña de quien ya entró y le abre una sesión nueva; las demás se cierran.</summary>
    public async Task<Result<SessionResponse>> ChangeAsync(int userId, string current, string password, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var account = await sessions.FindCredentialsByIdAsync(userId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<SessionResponse>(SignInRules.ProfileNotFound);
        }

        if (account.LockedUntil > now)
        {
            return Result.Failure<SessionResponse>(SignInRules.AccountLocked(WebKernel.ApiDates.Instant(account.LockedUntil.Value)));
        }

        // Los fallos cuentan para el mismo bloqueo que el inicio de sesión: un token robado no sirve para adivinar la contraseña
        if (!await hashing.RunAsync(() => Argon2idPasswordHasher.VerifyAsync(account.PasswordHash, current), cancellationToken))
        {
            await sessions.RecordFailedAttemptAsync(account.Email, now, cancellationToken);
            return Result.Failure<SessionResponse>(AccountRecoveryRules.WrongPassword);
        }

        if (await breached.ContainsAsync(password, cancellationToken))
        {
            return Result.Failure<SessionResponse>(RegistrationRules.PasswordBreached);
        }

        var hash = await HashAsync(password, cancellationToken);
        var refresh = refreshTokens.Issue(now);
        var profile = await sessions.InTransactionUnlessAsync(async cancel =>
        {
            await accounts.SetPasswordAsync(userId, hash, now, cancel);
            var opened = await sessions.OpenSessionAsync(userId, refresh, now, cancel);
            return (opened ? await sessions.FindProfileAsync(userId, cancel) : null, opened);
        }, cancellationToken);
        return profile is null
            ? Result.Failure<SessionResponse>(SignInRules.LockedOrDisabled)
            : Result.Success(issuer.Build(profile, refresh.Token));
    }

    public async Task<DomainError?> VerifyEmailAsync(string token, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var done = await sessions.InTransactionUnlessAsync(async cancel =>
        {
            if (await accounts.UseTokenAsync(OneTimeToken.EmailVerification, token, now, cancel) is not { } user)
            {
                return (false, false);
            }

            await accounts.MarkEmailVerifiedAsync(user, now, cancel);
            return (true, true);
        }, cancellationToken);
        return done ? null : AccountRecoveryRules.InvalidToken;
    }

    private Task<string> HashAsync(string password, CancellationToken cancellationToken) =>
        hashing.RunAsync(() => Argon2idPasswordHasher.HashAsync(password), cancellationToken);
}
