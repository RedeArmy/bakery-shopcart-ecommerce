using System.Globalization;
using Microsoft.Extensions.Configuration;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features;

/// <summary>
/// Tope de pedidos sin pago por adelantado que una dirección puede intentar al día (<c>CASH_ORDERS_PER_ADDRESS_PER_DAY</c>),
/// compartido por las réplicas. El tope por persona se salta con correos inventados; este no. Cuenta intentos, también los rechazados.
/// </summary>
internal sealed class CashOrderCap(IConfiguration configuration, ISharedRateLimitStore store, IClock clock)
{
    private const string Key = "CASH_ORDERS_PER_ADDRESS_PER_DAY";
    private const int Fallback = 10;
    private const int Maximum = 10_000;

    public static int LimitOf(IConfiguration settings)
    {
        var configured = settings[Key];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Fallback;
        }

        return int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= Maximum
            ? value
            : throw new InvalidOperationException($"{Key} must be a whole number from 1 to {Maximum}.");
    }

    public async Task<bool> AllowsAsync(string address, CancellationToken cancellationToken)
    {
        var hit = await store.HitAsync($"cash-order:ip:{address}", TimeSpan.FromDays(1), clock.UtcNow, cancellationToken);
        return hit.Count <= LimitOf(configuration);
    }
}
