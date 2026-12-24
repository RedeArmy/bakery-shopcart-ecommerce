using Microsoft.EntityFrameworkCore;

namespace ShopCart.Orders.Infrastructure;

/// <summary>Una línea del pedido con lo que ya se devolvió de ella.</summary>
internal sealed record ReturnableLine(
    int LineId, int Quantity, int ReturnedQuantity, decimal LineTotal, decimal RefundedAmount, int HolderId, int UnitsPerPack);

/// <summary>Las sentencias de una devolución. Van dentro de la transacción de <see cref="OrderWriter.RunAsync"/>, con el pedido ya bloqueado.</summary>
internal static class ReturnQueries
{
    public static Task<List<ReturnableLine>> ReturnableLinesAsync(this OrderWritesDbContext database, int orderId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<ReturnableLine>($"""
            SELECT l.IDOrderLine AS LineId, l.Quantity, l.ReturnedQuantity, l.LineTotal,
                   ISNULL((SELECT SUM(r.RefundAmount) FROM dbo.ReturnLines AS r WHERE r.IDOrderLine = l.IDOrderLine), 0) AS RefundedAmount,
                   v.IDStockHolder AS HolderId, v.UnitsPerPack
            FROM dbo.OrderLines AS l JOIN dbo.Variants AS v ON v.IDVariant = l.IDVariant
            WHERE l.IDOrder = {orderId}
            """).ToListAsync(cancellationToken);

    public static async Task<int> InsertReturnAsync(
        this OrderWritesDbContext database, int orderId, string type, string reason, decimal amount, int actor, DateTime now,
        CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"""
            INSERT INTO dbo.Returns (IDOrder, Type, Reason, RefundAmount, IDUser, CreatedAt)
            VALUES ({orderId}, {type}, {reason}, {amount}, {actor}, {now});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
            """).ToListAsync(cancellationToken))[0];

    /// <summary>Anota la línea devuelta y suma las unidades a lo ya devuelto de la línea del pedido.</summary>
    public static async Task AddReturnLineAsync(
        this OrderWritesDbContext database, int returnId, int lineId, int quantity, int returnedAfter, decimal amount,
        CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.ReturnLines (IDReturn, IDOrderLine, Quantity, RefundAmount) VALUES ({returnId}, {lineId}, {quantity}, {amount})
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.OrderLines SET ReturnedQuantity = {returnedAfter} WHERE IDOrderLine = {lineId}", cancellationToken);
    }

    public static async Task<int> InsertReturnRefundAsync(
        this OrderWritesDbContext database, int paymentId, int returnId, decimal amount, string reason, DateTime now,
        CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"""
            INSERT INTO dbo.Refunds (IDPayment, IDReturn, Amount, Reason, Status, CreatedAt)
            VALUES ({paymentId}, {returnId}, {amount}, {reason}, N'Pending', {now});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
            """).ToListAsync(cancellationToken))[0];
}
