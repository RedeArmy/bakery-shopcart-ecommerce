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

/// <summary>De una categoría, solo si existe y está activa.</summary>
internal sealed class CategoryRef
{
    public int Id { get; init; }

    public bool IsActive { get; init; }
}
