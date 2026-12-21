namespace ShopCart.Coupons.Infrastructure;

/// <summary>Un cupón. <c>UsageCount</c> lo mueve la creación del pedido, no la administración: no se escribe desde aquí.</summary>
internal sealed class CouponRow
{
    public int Id { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public decimal Value { get; set; }

    public decimal MinimumAmount { get; set; }

    public DateTime StartsAt { get; set; }

    public DateTime EndsAt { get; set; }

    public int? TotalUsageLimit { get; set; }

    public int? PerCustomerUsageLimit { get; set; }

    public int UsageCount { get; init; }

    public int? CategoryId { get; set; }

    public bool IsActive { get; set; }
}

/// <summary>
/// El alta de un cupón, por la vista que no tiene los usos (V0044): la cuenta de la aplicación no puede escribirlos al crear.
/// </summary>
internal sealed class CouponCreationRow
{
    public int Id { get; set; }

    public string Code { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public decimal Value { get; init; }

    public decimal MinimumAmount { get; init; }

    public DateTime StartsAt { get; init; }

    public DateTime EndsAt { get; init; }

    public int? TotalUsageLimit { get; init; }

    public int? PerCustomerUsageLimit { get; init; }

    public int? CategoryId { get; init; }

    public bool IsActive { get; init; }
}

/// <summary>De una categoría, solo si existe y está activa.</summary>
internal sealed class CategoryRef
{
    public int Id { get; init; }

    public bool IsActive { get; init; }
}
