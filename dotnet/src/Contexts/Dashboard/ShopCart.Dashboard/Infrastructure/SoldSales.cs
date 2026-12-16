using ShopCart.Dashboard.Domain;

namespace ShopCart.Dashboard.Infrastructure;

/// <summary>
/// Qué es una venta (ADR-0009), el mismo criterio que <c>VW_Dashboard_SoldOrders</c> y <c>VW_Dashboard_SoldLines</c>: un pedido pagado y no
/// cancelado, contado por el instante en que se pagó, con sus devoluciones descontadas aparte.
/// </summary>
internal static class SoldSales
{
    private const byte Cancelled = 6;

    /// <summary>Los pedidos vendidos dentro del rango, sin descontar sus devoluciones.</summary>
    public static IQueryable<OrderRow> SoldOrders(this DashboardDbContext database, ReportRange range)
    {
        var from = range.FromUtc;
        var to = range.ToUtc;
        return database.Orders.Where(order =>
            order.PaidAt != null && order.StatusId != Cancelled && order.PaidAt >= from && order.PaidAt < to);
    }

    /// <summary>Las líneas de los pedidos vendidos dentro del rango, con el producto de su variante. La categoría es la congelada en la línea.</summary>
    public static IQueryable<SoldLine> SoldLines(this DashboardDbContext database, ReportRange range) =>
        from line in database.OrderLines
        join order in database.SoldOrders(range) on line.OrderId equals order.Id
        join variant in database.Variants on line.VariantId equals variant.Id
        select new SoldLine
        {
            Id = line.Id,
            OrderId = line.OrderId,
            CategoryId = line.CategoryId,
            ProductId = variant.ProductId,
            Units = line.Quantity - line.ReturnedQuantity,
            LineTotal = line.LineTotal,
        };

    /// <summary>Lo devuelto en las líneas vendidas, por línea de devolución, para descontarlo de su categoría o su producto.</summary>
    public static IQueryable<SoldRefund> SoldRefunds(this DashboardDbContext database, IQueryable<SoldLine> lines) =>
        from refund in database.ReturnLines
        join line in lines on refund.OrderLineId equals line.Id
        select new SoldRefund { CategoryId = line.CategoryId, ProductId = line.ProductId, Amount = refund.RefundAmount };
}

internal sealed class SoldLine
{
    public int Id { get; init; }

    public int OrderId { get; init; }

    public int CategoryId { get; init; }

    public int ProductId { get; init; }

    public int Units { get; init; }

    public decimal LineTotal { get; init; }
}

internal sealed class SoldRefund
{
    public int CategoryId { get; init; }

    public int ProductId { get; init; }

    public decimal Amount { get; init; }
}
