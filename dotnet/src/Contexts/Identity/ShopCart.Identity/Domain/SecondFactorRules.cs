using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Las reglas del segundo factor del personal, con los códigos de error que ve el cliente.</summary>
public static class SecondFactorRules
{
    public const int RecoveryCodeCount = 10;

    public static readonly DomainError ChallengeInvalid = new("CHALLENGE_INVALID", "The sign-in step is invalid or expired; sign in again");
    public static readonly DomainError CodeInvalid = new("SECOND_FACTOR_INVALID", "The code is incorrect");
    public static readonly DomainError AlreadyEnrolled = new("SECOND_FACTOR_ALREADY_ENROLLED", "The second factor is already set up for this account");
    public static readonly DomainError NotEnrolled = new("SECOND_FACTOR_NOT_ENROLLED", "The account has no second factor to check");
    public static readonly DomainError NotStarted = new("SECOND_FACTOR_NOT_STARTED", "Start the setup first to get a secret");
    public static readonly DomainError NotStaff = new("BUSINESS_RULE_VIOLATION", "Only staff accounts use a second factor.");
}
