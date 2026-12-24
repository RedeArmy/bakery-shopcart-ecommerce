using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>
/// El carrito se lee y se escribe con SQL directo sobre unos pocos tipos sin tabla: la lectura junta carritos, variantes, existencias,
/// cupones y categorías, y el esquema lo crean los scripts V* (ADR-0032), no EF. Los permisos son los de V0045 y V0047.
/// </summary>
internal sealed class CartDbContext(DbContextOptions<CartDbContext> options) : DbContext(options)
{
    // Lo único que se guarda con EF es la entrada de la bitácora del pedido creado
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.MapAuditedWrites();
}

internal sealed record CartHeader(int Id, int? UserId, int? CouponId);

internal sealed record LineRow(
    int Id,
    int VariantId,
    string Sku,
    string ProductName,
    int Quantity,
    string? Inscription,
    decimal Price,
    int FreeUnits,
    int UnitsPerPack,
    bool IsActive,
    int CategoryId);

internal sealed record CouponRow(
    int Id,
    string Code,
    string Type,
    decimal Value,
    decimal MinimumAmount,
    bool IsActive,
    DateTime StartsAt,
    DateTime EndsAt,
    int? TotalUsageLimit,
    int UsageCount,
    int? PerCustomerUsageLimit,
    int? CategoryId);

internal sealed record VariantInfo(bool IsAvailable, int LeadTimeDays);

internal sealed record StockRow(int VariantId, int FreeUnits, int OwnReservedUnits, int UnitsPerPack);
