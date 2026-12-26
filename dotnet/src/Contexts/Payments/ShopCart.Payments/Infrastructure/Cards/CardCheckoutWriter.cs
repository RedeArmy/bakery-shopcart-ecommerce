using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>El pago con tarjeta de un pedido propio, con lo que hace falta para pedir su cobro.</summary>
internal sealed record CardPayment(
    int PaymentId, byte StatusId, decimal Amount, DateTime ExpiresAt, string OrderNumber, bool MethodActive,
    string? Provider, string? Reference, string? Url);

/// <summary>
/// Lee el pago y guarda el cobro creado. No hay transacción abierta mientras responde el proveedor: se escribe después con una
/// condición, y si otra solicitud ya guardó el suyo gana el primero.
/// </summary>
internal sealed class CardCheckoutWriter(PaymentsDbContext database)
{
    private static readonly AuditSubject Payments = new("Payments", "Payment");

    public async Task<CardPayment?> FindAsync(int userId, int orderId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<CardPayment>($"""
            SELECT TOP (1) p.IDPayment AS PaymentId, p.IDPaymentStatus AS StatusId, p.Amount, p.ExpiresAt, o.OrderNumber,
                   m.IsActive AS MethodActive, p.Provider, p.ExternalReference AS Reference, p.ExternalPaymentUrl AS Url
            FROM dbo.Orders AS o
            JOIN dbo.Payments AS p ON p.IDOrder = o.IDOrder
            JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
            WHERE o.IDOrder = {orderId} AND o.IDUser = {userId} AND m.Kind = N'Card'
            ORDER BY p.IDPayment DESC
            """).ToListAsync(cancellationToken)).SingleOrDefault();

    public async Task<bool> OwnsAsync(int userId, int orderId, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Orders WHERE IDOrder = {orderId} AND IDUser = {userId}")
            .ToListAsync(cancellationToken)).Count > 0;

    /// <returns>Falso si el pago dejó de estar pendiente o ya tiene un cobro guardado.</returns>
    public Task<bool> StoreAsync(int userId, int paymentId, string provider, HostedCheckout checkout, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var stored = await database.Database.ExecuteSqlAsync($"""
                UPDATE dbo.Payments SET Provider = {provider}, ExternalReference = {checkout.Reference}, ExternalPaymentUrl = {checkout.Url}
                WHERE IDPayment = {paymentId} AND IDPaymentStatus = 1 AND ExternalReference IS NULL
                """, cancel) == 1;
            if (stored)
            {
                database.Record(userId, Payments, paymentId, "Update", null, new { Provider = provider, ExternalReference = checkout.Reference });
                await database.SaveChangesAsync(cancel);
            }

            await transaction.CommitAsync(cancel);
            return stored;
        }, cancellationToken);
}
