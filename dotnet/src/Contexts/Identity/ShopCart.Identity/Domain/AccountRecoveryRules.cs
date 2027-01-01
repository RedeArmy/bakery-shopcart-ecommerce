using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

public static class AccountRecoveryRules
{
    /// <summary>El mismo error para un enlace desconocido, usado o vencido: no hay nada que distinguir desde fuera.</summary>
    public static readonly DomainError InvalidToken = new("INVALID_TOKEN", "The link is invalid or has expired");

    public static readonly DomainError WrongPassword = new("WRONG_PASSWORD", "The current password is incorrect");
}
