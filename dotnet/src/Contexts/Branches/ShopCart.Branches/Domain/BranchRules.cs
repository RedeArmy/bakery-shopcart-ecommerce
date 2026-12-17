using ShopCart.SharedKernel;

namespace ShopCart.Branches.Domain;

/// <summary>Lo que el administrador escribe de una sucursal.</summary>
public sealed record BranchDetails(string Name, string Line1, string Municipality, string Department, string? Phone, string? OpeningHours);

/// <summary>Las reglas que antes vivían en <c>SP_Branches_*</c>, con sus mismos códigos de error.</summary>
public static class BranchRules
{
    /// <summary>Pendiente de pago, pagado, en preparación y despachado: todavía hay alguien esperando recoger o recibir (S0002).</summary>
    public static readonly IReadOnlyList<byte> OpenOrderStatuses = [1, 2, 3, 4];

    public static readonly DomainError NotAdministrator = new("BUSINESS_RULE_VIOLATION", "Only an active administrator can manage the branches.");
    public static readonly DomainError NotFound = new("NOT_FOUND", "Branch not found.");
    public static readonly DomainError NameInUse = new("BRANCH_NAME_IN_USE", "An active branch with that name already exists.");
    public static readonly DomainError Inactive = new("BRANCH_INACTIVE", "A deactivated branch cannot be edited; create a new one.");
    public static readonly DomainError HasOpenOrders = new("BRANCH_HAS_OPEN_ORDERS", "The branch still has orders waiting to be picked up.");
}
