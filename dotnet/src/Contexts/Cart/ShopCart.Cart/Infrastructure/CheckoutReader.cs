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
                                 N'MaxOpenCashOrders', N'MaxCashOrderUnits', N'MaxCashDaysAhead',
                                 N'ClosedWeekdays', N'MaxOrdersPerDay')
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
            Within(Read("MaxCashDaysAhead", defaults.MaxCashDaysAhead), 7, 730, defaults.MaxCashDaysAhead),
            // Siete días cerrados dejarían la tienda sin fechas: un valor así se descarta
            Within(Read("ClosedWeekdays", 0), 0, 126, 0),
            Within(Read("MaxOrdersPerDay", 0), 0, 999, 0));
    }

    /// <summary>Los días cerrados y los llenos entre la primera y la última fecha que se aceptan para este carrito.</summary>
    public async Task<ProductionCalendar> CalendarAsync(CheckoutSettings settings, int leadDays, DateTime now, CancellationToken cancellationToken)
    {
        var from = DeliveryWindow.LocalDay(now).AddDays(leadDays);
        var to = DeliveryWindow.LatestDate(leadDays, now, settings);
        var closed = await database.Database.SqlQuery<DateOnly>(
            $"SELECT ClosedDate AS Value FROM dbo.ClosedDates WHERE ClosedDate BETWEEN {from} AND {to}").ToListAsync(cancellationToken);
        // Estado 6 de la semilla: pedido cancelado. Un pedido sin pagar ocupa su lugar hasta que vence
        var full = settings.MaxOrdersPerDay == 0
            ? []
            : await database.Database.SqlQuery<DateOnly>($"""
                SELECT RequestedDeliveryDate AS Value FROM dbo.Orders
                WHERE IDOrderStatus <> 6 AND RequestedDeliveryDate BETWEEN {from} AND {to}
                GROUP BY RequestedDeliveryDate HAVING COUNT(*) >= {settings.MaxOrdersPerDay}
                """).ToListAsync(cancellationToken);
        return new ProductionCalendar(settings.ClosedWeekdays, closed.ToHashSet(), full.ToHashSet());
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
