using ShopCart.SharedKernel;

namespace ShopCart.Orders.Domain;

/// <summary>Las razones por las que una devolución no se registra y cuánto se devuelve por las unidades de una línea.</summary>
internal static class ReturnRules
{
    private const string BusinessRule = "BUSINESS_RULE_VIOLATION";

    public const string RepeatedLine = "Each line needs an idOrderLine and a quantity of at least 1, and a line cannot repeat.";

    public static readonly DomainError NotStaff = new(BusinessRule, "Only an active operator or administrator can register a return.");

    public static readonly DomainError NotDelivered = new(OrderRules.InvalidTransition, "Only a delivered order can be returned.");

    public static readonly DomainError LineNotFound = new("NOT_FOUND", "Order line not found.");

    public static readonly DomainError QuantityExceeded = new("RETURN_QUANTITY_EXCEEDED", "A line has fewer units pending return than requested.");

    public static readonly DomainError NoApprovedPayment = new(BusinessRule, "The order has no approved payment to refund.");

    /// <summary>
    /// Los centavos que se devuelven por <paramref name="requested"/> unidades, o nulo si quedan menos por devolver. Cada unidad vale
    /// su parte del total redondeada al par; las últimas pendientes devuelven lo que falta, así la suma es exactamente el total.
    /// </summary>
    public static long? RefundCents(long lineCents, int quantity, int returned, long priorCents, int requested)
    {
        var pending = quantity - returned;
        if (requested < 1 || requested > pending)
        {
            return null;
        }

        return requested == pending ? lineCents - priorCents : HalfEven.Divide(lineCents * requested, quantity);
    }
}
