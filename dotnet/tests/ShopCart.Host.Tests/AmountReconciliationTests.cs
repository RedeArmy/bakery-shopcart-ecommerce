using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Audit.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La conciliación diaria (antes <c>SP_Jobs_ReconcileAmounts</c>).</summary>
[Trait("Category", "Database")]
public sealed class AmountReconciliationTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    // cspell:disable
    [Fact]
    public async Task A_mismatch_is_audited_with_the_counts_and_a_sample()
    {
        // Existencias sin movimiento en el libro: el control de inventario lo detecta
        var sku = Guid.NewGuid().ToString("N")[..20];
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Categories (Name) VALUES (N'Reconcile {sku}');
            INSERT INTO dbo.Products (IDCategory, Name) VALUES (SCOPE_IDENTITY(), N'Reconcile {sku}');
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'{sku}', 1, 7);
            """);
        try
        {
            var last = await LastEntryAsync();

            await RunAsync();

            var rows = await database.QueryAsync(
                $"SELECT EntityName, Action, NewValue FROM dbo.AuditLog WHERE Module = N'Reconciliation' AND IDAuditLog > {last}");
            var entry = rows.ShouldHaveSingleItem();
            entry["Action"].ShouldBe("Create");
            var value = JsonNode.Parse((string)entry["NewValue"]!)!;
            var expected = await NumberAsync("SELECT COUNT(*) AS N FROM dbo.VW_Inventory_Reconciliation");
            value["inventory"]!.GetValue<int>().ShouldBe(expected);
            value["amounts"]!.GetValue<int>().ShouldBe(await NumberAsync("SELECT COUNT(*) AS N FROM dbo.VW_Reconciliation_Amounts"));
            value["inventoryRows"]!.AsArray().Count.ShouldBe(Math.Min(expected, 20));
            value["inventoryRows"]![0]!["issue"].ShouldNotBeNull();
        }
        finally
        {
            await database.ExecuteAsync($"""
                DELETE FROM dbo.Variants WHERE SKU = N'{sku}';
                DELETE FROM dbo.Products WHERE Name = N'Reconcile {sku}';
                DELETE FROM dbo.Categories WHERE Name = N'Reconcile {sku}';
                """);
        }
    }

    [Fact]
    public async Task A_run_is_skipped_while_another_instance_holds_the_lock()
    {
        var last = await LastEntryAsync();
        await using var other = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await other.OpenAsync(TestContext.Current.CancellationToken);
        await using var take = new SqlCommand(
            "EXEC sys.sp_getapplock @Resource = N'Job:ReconcileAmounts', @LockMode = N'Exclusive', @LockOwner = N'Session';", other);
        await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        await RunAsync();

        (await LastEntryAsync()).ShouldBe(last);
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.VW_Reconciliation_Amounts")]
    [InlineData("SELECT * FROM dbo.VW_Inventory_Reconciliation")]
    public async Task The_application_account_reads_the_reconciliation_views(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private async Task RunAsync()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);
        await host.Services.GetRequiredService<AmountReconciliation>().RunAsync(TestContext.Current.CancellationToken);
    }

    private Task<int> LastEntryAsync() => NumberAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS N FROM dbo.AuditLog");

    private async Task<int> NumberAsync(string sql) =>
        Convert.ToInt32((await database.QueryAsync(sql))[0].Values.First(), System.Globalization.CultureInfo.InvariantCulture);
}
