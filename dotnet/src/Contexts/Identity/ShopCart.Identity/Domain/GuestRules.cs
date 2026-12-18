using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Las reglas de las cuentas de invitado, que antes vivían en <c>SP_Users_CreateGuest</c> y <c>SP_Users_SetGuestContact</c>.</summary>
public static class GuestRules
{
    /// <summary>Dominio reservado (RFC 2606): nadie puede registrarlo, así que el correo provisional nunca es de una persona real.</summary>
    public const string PlaceholderDomain = "guest.invalid";

    /// <summary>El hash de un invitado: no es una credencial, es un valor que ningún hash produce, así que la cuenta nunca inicia sesión. La vista de V0036 exige este valor.</summary>
    public const string NeverMatchingHash = "!";

    // El nombre provisional es un dato en español: lo ve el personal en un pedido hasta que el invitado da su nombre
    // cspell:disable-next-line
    public const string PlaceholderName = "Invitado";

    public static readonly DomainError AccountNotFound = new("NOT_FOUND", "Account not found.");
    public static readonly DomainError NotAGuest = new("BUSINESS_RULE_VIOLATION", "Only a guest account has contact data of its own.");

    /// <summary>Aceptar el correo de una cuenta registrada dejaría a cualquiera hacerse pasar por su dueño: esa persona debe iniciar sesión.</summary>
    public static readonly DomainError EmailBelongsToAccount =
        new("EMAIL_BELONGS_TO_ACCOUNT", "The email belongs to a registered account; sign in instead.");

    public static string NewPlaceholderEmail() => $"guest-{Guid.NewGuid():N}@{PlaceholderDomain}";
}
