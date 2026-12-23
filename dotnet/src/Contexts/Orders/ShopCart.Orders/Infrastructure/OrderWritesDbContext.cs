using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Orders.Infrastructure;

/// <summary>
/// Las escrituras de pedidos. Solo mapea la cuenta que actúa y la bitácora: lo demás se escribe con sentencias que nombran cada
/// columna, que es lo que su rol tiene concedido.
/// </summary>
internal sealed class OrderWritesDbContext(DbContextOptions<OrderWritesDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.MapAuditedWrites();
}
