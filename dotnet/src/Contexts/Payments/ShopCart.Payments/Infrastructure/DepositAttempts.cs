using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Cuántos depósitos se le rechazaron a un pedido y cuántos admite: lo usan el cliente y quien revisa.</summary>
internal static class DepositAttempts
{
    private const byte Rejected = 4;
    private const int Default = 3;

    // IX_Payments_Order fuerza buscar solo los pagos de este pedido: sin él se choca con las filas sin confirmar de otros
    public static async Task<bool> UsedUpAsync(this PaymentsDbContext database, int orderId, CancellationToken cancellationToken)
    {
        var rejected = (await database.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value FROM dbo.Payments WITH (INDEX(IX_Payments_Order)) WHERE IDOrder = {orderId} AND IDPaymentStatus = {Rejected}
            """).ToListAsync(cancellationToken))[0];
        return rejected >= await database.SettingAsync("MaxDepositAttempts", Default, cancellationToken);
    }

    public static async Task<int> SettingAsync(this PaymentsDbContext database, string key, int fallback, CancellationToken cancellationToken)
    {
        var configured = await database.Database.SqlQuery<string>($"SELECT SettingValue AS Value FROM dbo.Configuration WHERE SettingKey = {key}")
            .ToListAsync(cancellationToken);
        return int.TryParse(configured.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }
}
