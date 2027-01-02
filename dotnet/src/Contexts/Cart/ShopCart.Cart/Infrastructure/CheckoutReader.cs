using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;

namespace ShopCart.Cart.Infrastructure;

/// <summary>Un método de pago activo, tal como lo deja el mantenimiento.</summary>
internal sealed record MethodRow(byte Id, string Code, string Kind, string Title, string? Description, bool AppliesToDelivery, bool AppliesToPickup)
{
    public bool AppliesTo(string fulfilment) => fulfilment == "Delivery" ? AppliesToDelivery : AppliesToPickup;
}

internal sealed record BankAccountRow(
    int Id,
    string BankName,
    string AccountType,
    string AccountNumber,
    string HolderName,
    string Currency,
    string? Instructions,
    bool IsActive);

internal sealed record SettingRow(string SettingKey, string SettingValue);

/// <summary>Lo que se lee para ofrecer las formas de pago y para fechar el pedido.</summary>
internal sealed class CheckoutReader(CartDbContext database)
{
    public async Task<CheckoutSettings> SettingsAsync(CancellationToken cancellationToken)
    {
        var values = (await database.Database.SqlQuery<SettingRow>($"""
            SELECT SettingKey, SettingValue FROM dbo.Configuration
            WHERE SettingKey IN (N'ReservationMinutes', N'MinDepositHours', N'DepositReservationHours', N'MaxDeliveryDaysAhead',
                                 N'MaxOpenCashOrders', N'MaxCashOrderUnits', N'MaxCashDaysAhead')
            """).ToListAsync(cancellationToken)).ToDictionary(row => row.SettingKey, row => row.SettingValue, StringComparer.OrdinalIgnoreCase);
        var defaults = new CheckoutSettings();
        int Read(string key, int fallback) =>
            values.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                ? number
                : fallback;
        return new CheckoutSettings(
            Read("ReservationMinutes", defaults.ReservationMinutes),
            Read("MinDepositHours", defaults.MinDepositHours),
            Read("DepositReservationHours", defaults.DepositReservationHours),
            // Un valor fuera de rango usa el predeterminado: un tope no puede quedar apagado ni desbordar las fechas por un dato mal escrito
            Within(Read("MaxDeliveryDaysAhead", defaults.MaxDeliveryDaysAhead), 1, 730, defaults.MaxDeliveryDaysAhead),
            Within(Read("MaxOpenCashOrders", defaults.MaxOpenCashOrders), 1, 100, defaults.MaxOpenCashOrders),
            Within(Read("MaxCashOrderUnits", defaults.MaxCashOrderUnits), 1, 999, defaults.MaxCashOrderUnits),
            Within(Read("MaxCashDaysAhead", defaults.MaxCashDaysAhead), 7, 730, defaults.MaxCashDaysAhead));
    }

    private static int Within(int value, int minimum, int maximum, int fallback) =>
        value >= minimum && value <= maximum ? value : fallback;

    /// <summary>Los métodos activos, en el orden en que se muestran.</summary>
    public Task<List<MethodRow>> ActiveMethodsAsync(CancellationToken cancellationToken) =>
        database.Database.SqlQuery<MethodRow>($"""
            SELECT IDPaymentMethod AS Id, Code, Kind, ISNULL(Title, Name) AS Title, Description, AppliesToDelivery, AppliesToPickup
            FROM dbo.PaymentMethods WHERE IsActive = 1 ORDER BY IDPaymentMethod
            """).ToListAsync(cancellationToken);

    public Task<List<BankAccountRow>> ActiveBankAccountsAsync(CancellationToken cancellationToken) =>
        database.Database.SqlQuery<BankAccountRow>($"""
            SELECT IDBankAccount AS Id, BankName, AccountType, AccountNumber, HolderName, Currency, Instructions, IsActive
            FROM dbo.BankAccounts WHERE IsActive = 1 ORDER BY BankName, IDBankAccount
            """).ToListAsync(cancellationToken);

    /// <summary>La anticipación la marca el producto que más tiempo necesita del carrito.</summary>
    public async Task<int> LeadDaysAsync(int? cartId, CancellationToken cancellationToken) =>
        cartId is null
            ? 0
            : (await database.Database.SqlQuery<int>($"""
                SELECT ISNULL(MAX(CAST(p.LeadTimeDays AS INT)), 0) AS Value
                FROM dbo.CartItems AS ci JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
                WHERE ci.IDCart = {cartId}
                """).ToListAsync(cancellationToken)).Single();
}
