using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Identity.Features;

/// <summary>Lo que dice el servidor cuando la contraseña ya está bien pero falta el segundo paso (<c>SecondFactorChallenge</c> del contrato).</summary>
public sealed record SecondFactorChallenge(string Step, string ChallengeToken, int ExpiresIn)
{
    /// <summary>La cuenta ya tiene el factor: falta escribir un código.</summary>
    public const string Verify = "verify";

    /// <summary>La cuenta es del personal y aún no lo tiene: tiene que activarlo para entrar.</summary>
    public const string Enrol = "enrol";
}

/// <summary>Quién es el personal: las cuentas que no pueden entrar solo con la contraseña.</summary>
internal static class StaffRoles
{
    public static bool Includes(string role) => role is AccessRoles.Operator or AccessRoles.Administrator;
}

/// <summary>
/// Los pasos que comparten el segundo paso del inicio de sesión y la activación: reconocer a quien presenta el desafío, no dejar pasar a una
/// cuenta bloqueada o desactivada, y comprobar un código (de la aplicación de autenticación o de recuperación) contando cada fallo como un
/// intento fallido de la cuenta, el mismo contador que el de la contraseña.
/// </summary>
internal sealed class SecondFactorAccess(SessionStore sessions, SecondFactorStore factors, SecondFactorKeys keys, IClock clock)
{
    public async Task<Result<Credentials>> ResolveAsync(string challenge, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        if (keys.ReadChallenge(challenge, now) is not { } userId
            || await sessions.FindCredentialsByIdAsync(userId, cancellationToken) is not { } account)
        {
            return Result.Failure<Credentials>(SecondFactorRules.ChallengeInvalid);
        }

        if (account.LockedUntil > now)
        {
            return Result.Failure<Credentials>(SignInRules.AccountLocked(ApiDates.Instant(account.LockedUntil.Value)));
        }

        if (!account.IsActive)
        {
            return Result.Failure<Credentials>(SignInRules.AccountDisabled);
        }

        return StaffRoles.Includes(account.RoleName) ? Result.Success(account) : Result.Failure<Credentials>(SecondFactorRules.NotStaff);
    }

    public SecondFactorChallenge Challenge(string step, int userId) =>
        new(step, keys.IssueChallenge(userId, clock.UtcNow.UtcDateTime), (int)SecondFactorKeys.ChallengeLifetime.TotalSeconds);

    /// <summary>Un código de la aplicación vale una sola vez; uno de recuperación también. Cualquier fallo suma un intento fallido a la cuenta.</summary>
    public async Task<bool> AcceptAsync(Credentials account, SecondFactorRow factor, string code, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var normalised = SecondFactorStore.Normalise(code);
        var accepted = false;
        if (Totp.LooksLikeCode(normalised))
        {
            var step = Totp.Match(keys.Decrypt(factor.Secret), normalised, Totp.StepOf(now));
            accepted = step is { } matched && await factors.AcceptStepAsync(account.Id, matched, cancellationToken);
        }
        else if (SecondFactorStore.LooksLikeRecoveryCode(normalised))
        {
            accepted = await factors.UseRecoveryCodeAsync(account.Id, keys.HashRecoveryCode(normalised), now, cancellationToken);
        }

        if (!accepted)
        {
            await sessions.RecordFailedAttemptAsync(account.Email, now, cancellationToken);
        }

        return accepted;
    }
}
