namespace ShopCart.Orders.Infrastructure;

internal sealed class OrderRow
{
    public int Id { get; init; }

    public string OrderNumber { get; init; } = string.Empty;

    public int UserId { get; init; }

    public byte StatusId { get; init; }

    public string? CouponCode { get; init; }

    public string? DeliveryRecipient { get; init; }

    public string? DeliveryPhone { get; init; }

    public string? DeliveryLine1 { get; init; }

    public string? DeliveryMunicipality { get; init; }

    public string? DeliveryDepartment { get; init; }

    public DateOnly RequestedDeliveryDate { get; init; }

    public string FulfilmentType { get; init; } = string.Empty;

    public int? BranchId { get; init; }

    public string? PickupBranchName { get; init; }

    public string? PickupBranchAddress { get; init; }

    public string? DeliveryNotes { get; init; }

    public decimal Subtotal { get; init; }

    public decimal Discount { get; init; }

    public decimal Shipping { get; init; }

    public decimal Total { get; init; }

    public decimal TaxableBase { get; init; }

    public decimal Vat { get; init; }

    public DateTime CreatedAt { get; init; }

    public DateTime? PaidAt { get; init; }
}

internal sealed class OrderLineRow
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public int VariantId { get; init; }

    public string Sku { get; init; } = string.Empty;

    public string ProductName { get; init; } = string.Empty;

    public string Attributes { get; init; } = string.Empty;

    public int Quantity { get; init; }

    public decimal UnitPrice { get; init; }

    public decimal LineDiscount { get; init; }

    public decimal LineTotal { get; init; }

    public int ReturnedQuantity { get; init; }

    public string? Inscription { get; init; }
}

internal sealed class OrderStatusRow
{
    public byte Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class OrderHistoryRow
{
    public long Id { get; init; }

    public int OrderId { get; init; }

    public byte? PreviousStatusId { get; init; }

    public byte NewStatusId { get; init; }

    public string? Comment { get; init; }

    public DateTime CreatedAt { get; init; }
}

internal sealed class PaymentRow
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public byte StatusId { get; init; }
}

internal sealed class PaymentStatusRow
{
    public byte Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class PaymentHistoryRow
{
    public long Id { get; init; }

    public int PaymentId { get; init; }

    public byte NewStatusId { get; init; }

    public DateTime CreatedAt { get; init; }
}

/// <summary>De <c>dbo.Users</c> solo lo que un pedido muestra del comprador y el rol de quien pregunta.</summary>
internal sealed class BuyerRow
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public byte RoleId { get; init; }
}
