using ShopCart.SharedKernel;

namespace ShopCart.Orders.Domain;

/// <summary>Las razones por las que un pedido no cambia, con los códigos y mensajes que daban los procedimientos.</summary>
internal static class OrderRules
{
    public const string InvalidTransition = "INVALID_STATE_TRANSITION";

    private const string BusinessRule = "BUSINESS_RULE_VIOLATION";

    public static readonly DomainError NotFound = new("NOT_FOUND", "Order not found.");

    public static readonly DomainError NotActive = new(BusinessRule, "The actor is not an active user.");

    public static readonly DomainError NotStaff = new(BusinessRule, "Only an active operator or administrator can change the status of an order.");

    public static readonly DomainError OnlyOperatorDelivers = new(BusinessRule, "Only an operator can mark a home delivery order as delivered.");

    public static readonly DomainError NoApprovedPayment = new(BusinessRule, "The paid order has no approved payment to refund.");

    public static readonly DomainError CannotCancel = new(InvalidTransition, "An order that was dispatched can no longer be cancelled.");

    public static readonly DomainError CannotMove = new(InvalidTransition, "The order cannot move from its current status to the requested one.");

    public static readonly DomainError PickupNeverDispatched = new(InvalidTransition, "A pickup order is handed over at the branch and is never dispatched.");

    public static readonly DomainError DispatchFirst = new(InvalidTransition, "A delivery order must be dispatched before it is delivered.");
}
