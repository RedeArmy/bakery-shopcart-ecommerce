using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace ShopCart.Dashboard.Infrastructure;

/// <summary>Cuándo un carrito se considera abandonado (<c>FU_Carts_AbandonmentCutoff</c>): sin actividad desde hace <c>AbandonedCartHours</c>, 24 si falta.</summary>
internal static class Abandonment
{
    private const int DefaultHours = 24;

    public static async Task<DateTime> CutoffAsync(DashboardDbContext database, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var setting = await database.Settings
            .Where(row => row.Key == "AbandonedCartHours")
            .Select(row => row.Value)
            .FirstOrDefaultAsync(cancellationToken);
        var hours = int.TryParse(
            setting,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out var configured) ? configured : DefaultHours;

        // Las columnas son DATETIME2(3): se compara a la misma precisión
        var cutoff = now.UtcDateTime.AddHours(-hours);
        return new DateTime(cutoff.Ticks - (cutoff.Ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
    }
}
