namespace ShopCart.Inventory.Infrastructure;

/// <summary>De una variante, solo lo que mueve las existencias. <c>StockHolderId</c> es la variante cuyas unidades gasta (V0019).</summary>
internal sealed class StockRow
{
    public int Id { get; init; }

    public int StockHolderId { get; init; }

    public int OnHand { get; init; }

    public int Reserved { get; init; }
}

/// <summary>Un movimiento del libro. Solo se inserta: un disparador impide cambiarlo o borrarlo.</summary>
internal sealed class MovementRow
{
    public long Id { get; set; }

    public int VariantId { get; set; }

    public byte TypeId { get; set; }

    public int Quantity { get; set; }

    public int ResultingBalance { get; set; }

    public string Reason { get; set; } = string.Empty;

    public int UserId { get; set; }

    public int? OrderId { get; set; }

    public DateTime CreatedAt { get; set; }
}

internal sealed class MovementTypeRow
{
    public byte Id { get; init; }

    public string Name { get; init; } = string.Empty;
}

/// <summary>De <c>dbo.Users</c> solo el nombre de quien hizo el movimiento.</summary>
internal sealed class AuthorRow
{
    public int Id { get; init; }

    public string FullName { get; init; } = string.Empty;
}
