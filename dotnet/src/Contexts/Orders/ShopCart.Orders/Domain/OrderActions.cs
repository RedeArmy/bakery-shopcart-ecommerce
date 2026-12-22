namespace ShopCart.Orders.Domain;

/// <summary>Lo que se puede hacer con un pedido ahora mismo y lo que solo un operador puede hacer.</summary>
internal sealed record OrderActions(IReadOnlyList<string> Allowed, IReadOnlyList<string> OperatorOnly)
{
    // Roles de la semilla: 1 cliente, 2 operador, 3 administrador
    private const byte Customer = 1;
    private const byte Operator = 2;
    private const byte Administrator = 3;

    // Acción, desde qué estado, para qué entrega (null = cualquiera), ¿solo operador?, ¿puede el cliente?
    // Estados: 1 PendingPayment, 2 Paid, 3 InPreparation, 4 Dispatched, 5 Delivered, 7 PartiallyReturned
    private static readonly (string Action, byte From, string? Fulfilment, bool OperatorOnly, bool CustomerCan)[] Rules =
    [
        ("Prepare", 2, null, false, false),
        // A domicilio el pedido se despacha antes de entregarse; lo que se recoge en sucursal no sale a ninguna parte
        ("Dispatch", 3, "Delivery", false, false),
        ("Deliver", 3, "Pickup", false, false),
        // Quien reparte a domicilio es el operador; el administrador gestiona pero no entrega
        ("Deliver", 4, "Delivery", true, false),
        // Despachado en adelante ya salió de la pastelería: solo cabe devolverlo cuando esté entregado
        ("Cancel", 1, null, false, true),
        ("Cancel", 2, null, false, true),
        ("Cancel", 3, null, false, true),
        ("Return", 5, null, false, false),
        ("Return", 7, null, false, false),
    ];

    public static OrderActions For(byte status, string fulfilment, byte? role)
    {
        var possible = Rules
            .Where(rule => rule.From == status && (rule.Fulfilment is null || string.Equals(rule.Fulfilment, fulfilment, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(rule => rule.Action, StringComparer.Ordinal)
            .ToList();
        bool Allows((string Action, byte From, string? Fulfilment, bool OperatorOnly, bool CustomerCan) rule) => role switch
        {
            Operator => true,
            Administrator => !rule.OperatorOnly,
            Customer => rule.CustomerCan,
            _ => false,
        };
        return new OrderActions(
            [.. possible.Where(Allows).Select(rule => rule.Action)],
            role is Operator or Administrator ? [.. possible.Where(rule => !Allows(rule) && rule.OperatorOnly).Select(rule => rule.Action)] : []);
    }
}
