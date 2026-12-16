namespace ShopCart.Dashboard.Infrastructure;

// Cada fila describe solo las columnas que un reporte lee (V0023): el texto libre del cliente, el token del carrito y los datos de un
// pago no están concedidos a la cuenta de la aplicación y no aparecen aquí.

internal sealed class OrderRow
{
    public int Id { get; init; }

    public byte StatusId { get; init; }

    public decimal Total { get; init; }

    public DateTime? PaidAt { get; init; }
}

internal sealed class OrderLineRow
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public int VariantId { get; init; }

    public int CategoryId { get; init; }

    public int Quantity { get; init; }

    public int ReturnedQuantity { get; init; }

    public decimal LineTotal { get; init; }
}

internal sealed class ReturnRow
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public decimal RefundAmount { get; init; }
}

internal sealed class ReturnLineRow
{
    public int ReturnId { get; init; }

    public int OrderLineId { get; init; }

    public decimal RefundAmount { get; init; }
}

internal sealed class CartRow
{
    public int Id { get; init; }

    public int? UserId { get; init; }

    public string Status { get; init; } = string.Empty;

    public DateTime LastActivityAt { get; init; }
}

internal sealed class CartItemRow
{
    public int CartId { get; init; }

    public int VariantId { get; init; }

    public int Quantity { get; init; }
}

internal sealed class VariantRow
{
    public int Id { get; init; }

    public int ProductId { get; init; }

    public decimal Price { get; init; }
}

internal sealed class ProductRow
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class CategoryRow
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

internal sealed class PaymentRow
{
    public int Id { get; init; }

    public byte PaymentMethodId { get; init; }

    public byte PaymentStatusId { get; init; }
}

internal sealed class PaymentMethodRow
{
    public byte Id { get; init; }

    public string Kind { get; init; } = string.Empty;
}

internal sealed class SettingRow
{
    public string Key { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;
}

/// <summary>De <c>dbo.Users</c> solo lo que muestra un carrito abandonado: el nombre y el correo de quien lo dejó.</summary>
internal sealed class CustomerRow
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;
}
