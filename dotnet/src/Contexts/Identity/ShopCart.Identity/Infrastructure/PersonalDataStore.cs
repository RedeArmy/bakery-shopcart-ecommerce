// El nombre que queda en una cuenta borrada es un dato en español
// cspell:words N'Cuenta eliminada
using Microsoft.EntityFrameworkCore;
using ShopCart.PersistenceKernel;

namespace ShopCart.Identity.Infrastructure;

internal sealed record ExportedProfile(string Email, string FullName, string? Phone, DateTime CreatedAt);

internal sealed record ExportedAddress(
    string Label, string Recipient, string Phone, string Line1, string? Line2, string Municipality, string Department, string? Reference);

internal sealed record ExportedOrder(
    int IdOrder, string OrderNumber, string Status, DateTime CreatedAt, decimal Total, string FulfilmentType,
    string? DeliveryRecipient, string? DeliveryPhone, string? DeliveryLine1, string? DeliveryMunicipality, string? DeliveryDepartment,
    string? DeliveryNotes);

internal sealed record ExportedLine(int IdOrder, string ProductName, string Attributes, int Quantity, decimal UnitPrice, decimal LineTotal, string? Inscription);

/// <summary>
/// Lo que la tienda sabe de un cliente y cómo se borra (TD-49). Lee pedidos de otro contexto con sentencias propias: es la única
/// vista de conjunto de una persona y no cambia nada suyo.
/// </summary>
internal sealed class PersonalDataStore(SessionDbContext database)
{
    private static readonly AuditSubject Subject = new("Users", "User");

    public async Task<ExportedProfile?> ProfileAsync(int userId, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<ExportedProfile>($"SELECT Email, FullName, Phone, CreatedAt FROM dbo.Users WHERE IDUser = {userId} AND IsGuest = 0 AND IsActive = 1")
            .ToListAsync(cancellationToken)).SingleOrDefault();

    public Task<List<ExportedAddress>> AddressesAsync(int userId, CancellationToken cancellationToken) =>
        database.Database
            .SqlQuery<ExportedAddress>($"""
                SELECT Label, Recipient, Phone, Line1, Line2, Municipality, Department, Reference
                FROM dbo.Addresses WHERE IDUser = {userId}
                """)
            .ToListAsync(cancellationToken);

    public Task<List<ExportedOrder>> OrdersAsync(int userId, CancellationToken cancellationToken) =>
        database.Database
            .SqlQuery<ExportedOrder>($"""
                SELECT o.IDOrder AS IdOrder, o.OrderNumber, s.Name AS Status, o.CreatedAt, o.Total, o.FulfilmentType, o.DeliveryRecipient,
                    o.DeliveryPhone, o.DeliveryLine1, o.DeliveryMunicipality, o.DeliveryDepartment, o.DeliveryNotes
                FROM dbo.Orders AS o JOIN dbo.OrderStatuses AS s ON s.IDOrderStatus = o.IDOrderStatus
                WHERE o.IDUser = {userId}
                """)
            .ToListAsync(cancellationToken);

    public Task<List<ExportedLine>> LinesAsync(int userId, CancellationToken cancellationToken) =>
        database.Database
            .SqlQuery<ExportedLine>($"""
                SELECT l.IDOrder AS IdOrder, l.ProductName, l.Attributes, l.Quantity, l.UnitPrice, l.LineTotal, l.Inscription
                FROM dbo.OrderLines AS l JOIN dbo.Orders AS o ON o.IDOrder = l.IDOrder
                WHERE o.IDUser = {userId}
                """)
            .ToListAsync(cancellationToken);

    /// <summary>Un pedido sin terminar o un reembolso sin hacer: la tienda todavía necesita saber a quién atender.</summary>
    public async Task<bool> HasOpenBusinessAsync(int userId, CancellationToken cancellationToken) =>
        (await database.Database
            .SqlQuery<int>($"""
                SELECT CASE WHEN EXISTS (SELECT 1 FROM dbo.Orders WHERE IDUser = {userId} AND IDOrderStatus IN (1, 2, 3, 4))
                    OR EXISTS (SELECT 1 FROM dbo.Refunds AS r JOIN dbo.Payments AS p ON p.IDPayment = r.IDPayment
                               JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder WHERE o.IDUser = {userId} AND r.Status = N'Pending')
                    THEN 1 ELSE 0 END AS Value
                """)
            .ToListAsync(cancellationToken))[0] == 1;

    /// <summary>
    /// Sustituye lo que identifica a la persona, cierra sus sesiones y deja la cuenta sin forma de entrar. Los pedidos conservan su
    /// copia de los datos de entrega, que la tienda debe guardar como respaldo de la venta.
    /// </summary>
    public async Task EraseAsync(int userId, DateTime now, CancellationToken cancellationToken)
    {
        // El correo queda libre para otra cuenta; .invalid está reservado, así que nunca llega nada a nadie (RFC 2606)
        var email = $"erased-{userId}@erased.invalid";
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.VW_Customer_Erasure SET Email = {email}, FullName = N'Cuenta eliminada', Phone = NULL WHERE IDUser = {userId}", cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Users SET PasswordHash = N'!', IsActive = 0, TokenVersion = TokenVersion + 1, EmailVerifiedAt = NULL
            WHERE IDUser = {userId}
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Addresses SET Label = N'-', Recipient = N'Cuenta eliminada', Phone = N'-', Line1 = N'-', Line2 = NULL,
                Municipality = N'-', Department = N'-', Reference = NULL, IsActive = 0
            WHERE IDUser = {userId}
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.RefreshTokens SET RevokedAt = {now} WHERE IDUser = {userId} AND RevokedAt IS NULL", cancellationToken);
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.UserTokens SET UsedAt = {now} WHERE IDUser = {userId} AND UsedAt IS NULL", cancellationToken);
        database.Record(userId, Subject, userId, "Update", null, new { Account = "Erased" });
    }
}
