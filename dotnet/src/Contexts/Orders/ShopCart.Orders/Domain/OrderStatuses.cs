namespace ShopCart.Orders.Domain;

/// <summary>Los estados de la semilla S0002 que este contexto escribe o mira.</summary>
internal static class OrderStatuses
{
    public const byte PendingPayment = 1;

    public const byte InPreparation = 3;

    public const byte Dispatched = 4;

    public const byte Delivered = 5;

    public const byte Cancelled = 6;

    public const byte PartiallyReturned = 7;

    public const byte Returned = 8;
}
