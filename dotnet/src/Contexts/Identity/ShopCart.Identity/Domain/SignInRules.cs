using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Las reglas del inicio de sesión y de las sesiones, con los códigos y los textos que ya daba Express.</summary>
public static class SignInRules
{
    /// <summary>Desde el 5.º intento seguido la cuenta se bloquea 1 minuto y la duración se duplica con cada intento más, hasta 60.</summary>
    public const int AttemptsBeforeLock = 5;

    public static readonly DomainError InvalidCredentials = new("INVALID_CREDENTIALS", "The email or the password is incorrect");
    public static readonly DomainError AccountDisabled = new("ACCOUNT_DISABLED", "The account is disabled");
    public static readonly DomainError LockedOrDisabled = new("BUSINESS_RULE_VIOLATION", "The account is locked or disabled.");
    public static readonly DomainError RefreshInvalid = new("REFRESH_TOKEN_INVALID", "The refresh token is invalid or expired");
    public static readonly DomainError RefreshReused = new("REFRESH_TOKEN_REUSED", "The refresh token was already used; sign in again");
    public static readonly DomainError ProfileNotFound = new("NOT_FOUND", "User not found");

    /// <summary>Una cuenta bloqueada no prueba contraseñas: cada intento extra solo ayudaría a quien adivina.</summary>
    public static DomainError AccountLocked(string until) =>
        new("ACCOUNT_LOCKED", "The account is temporarily locked", new { lockedUntil = until });
}
