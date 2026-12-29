using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Audit.Infrastructure;

/// <summary>
/// Los importes y el inventario deben cuadrar siempre (antes <c>SP_Jobs_ReconcileAmounts</c>): si las vistas de conciliación devuelven
/// alguna fila, deja en la bitácora cuántas son y una muestra, y lo registra como error. El listado completo lo da
/// <c>/admin/system/reconciliation</c>.
/// </summary>
internal sealed partial class AmountReconciliation(
    IServiceScopeFactory scopes, IClock clock, IConfiguration configuration, ILogger<AmountReconciliation> log)
    : RecurringJob(configuration, log)
{
    protected override TimeSpan StartDelay => TimeSpan.FromSeconds(60);

    protected override TimeSpan Every(IConfiguration settings) =>
        TimeSpan.FromHours(WholeNumber(settings, "JOB_RECONCILE_HOURS", fallback: 24, minimum: 1, maximum: 168));

    public override async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var holder = scopes.CreateAsyncScope();
        await holder.ServiceProvider.GetRequiredService<ReconciliationDbContext>()
            .RunExclusivelyAsync("Job:ReconcileAmounts", () => ReconcileAsync(cancellationToken), cancellationToken);
    }

    private async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<ReconciliationDbContext>();
        var amounts = await CountAsync(database, $"SELECT COUNT(*) AS Value FROM dbo.VW_Reconciliation_Amounts", cancellationToken);
        var inventory = await CountAsync(database, $"SELECT COUNT(*) AS Value FROM dbo.VW_Inventory_Reconciliation", cancellationToken);
        if (amounts == 0 && inventory == 0)
        {
            return;
        }

        // Las primeras filas bastan para empezar a investigar
        var amountRows = await database.Database.SqlQuery<AmountDiscrepancy>($"""
            SELECT TOP (20) [Check], EntityKey, CAST(Expected AS VARCHAR(25)) AS Expected, CAST(Actual AS VARCHAR(25)) AS Actual
            FROM dbo.VW_Reconciliation_Amounts
            """).ToListAsync(cancellationToken);
        var inventoryRows = await database.Database.SqlQuery<InventoryDiscrepancy>($"""
            SELECT TOP (20) SKU AS Sku, Issue, Expected, Actual FROM dbo.VW_Inventory_Reconciliation
            """).ToListAsync(cancellationToken);
        database.Set<AuditRow>().Add(new AuditRow
        {
            Module = "Reconciliation",
            EntityName = "Reconciliation",
            EntityKey = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
            Action = "Create",
            NewValue = JsonSerializer.Serialize(new { amounts, inventory, amountRows, inventoryRows }, JsonSerializerOptions.Web),
        });
        await database.SaveChangesAsync(cancellationToken);
        Found(log, amounts, inventory);
    }

    private static async Task<int> CountAsync(DbContext database, FormattableString query, CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>(query).ToListAsync(cancellationToken))[0];

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Reconciliation found {Amounts} money and {Inventory} inventory discrepancies; see the audit log and /admin/system/reconciliation")]
    private static partial void Found(ILogger logger, int amounts, int inventory);

    private sealed record AmountDiscrepancy(string Check, string EntityKey, string? Expected, string? Actual);

    private sealed record InventoryDiscrepancy(string Sku, string Issue, long? Expected, long? Actual);
}
