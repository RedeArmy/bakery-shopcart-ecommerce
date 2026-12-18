using ShopCart.SharedKernel;

namespace ShopCart.Identity.Domain;

/// <summary>Las reglas que antes vivían en <c>SP_Users_SetStatus</c>, con sus mismos códigos de error.</summary>
public static class AccountStatusRules
{
    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can change the status of an account.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "User not found.");

    // Un administrador que se desactiva a sí mismo dejaría el sistema sin quien pueda reactivarlo
    public static readonly DomainError OwnAccount = new("BUSINESS_RULE_VIOLATION", "You cannot deactivate your own account.");
}
