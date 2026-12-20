using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Las reglas que antes vivían en <c>SP_Users_Register</c>.</summary>
public static class RegistrationRules
{
    /// <summary>El registro público solo crea clientes: el rol nunca llega de la petición.</summary>
    public const byte CustomerRole = 1;

    public static readonly DomainError EmailAlreadyRegistered = new("EMAIL_ALREADY_REGISTERED", "The email is already registered");
    public static readonly DomainError PasswordBreached = new("PASSWORD_BREACHED", "The password appears in a known data breach, choose another one");
}
