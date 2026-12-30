// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El libro de un producto muy vendido (60 000 movimientos, el volumen que medía el banco de rendimiento de la base): cuántas lecturas
/// lógicas cuesta cada página frente al procedimiento retirado. Se miden las sentencias que de verdad envía EF, así que un cambio
/// que vuelva a unir los renglones antes de paginar hace fallar la prueba.
/// </summary>
[Trait("Category", "Database")]
public sealed class InventoryLedgerVolumeTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const int Movements = 60_000;

    private const string Cleanup = """
        DECLARE @variants TABLE (IDVariant INT);
        INSERT INTO @variants SELECT v.IDVariant FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct WHERE p.Name = N'Prueba libro grande';
        DISABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.InventoryMovements WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.Variants WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        DELETE FROM dbo.Products WHERE Name = N'Prueba libro grande';
        DELETE FROM dbo.Categories WHERE Name = N'Prueba libro grande';
        """;

    private int _variant;
    private int _operator;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync($"""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'operador@librogrande.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (2, N'operador@librogrande.test', N'x', N'Operador del libro');
            DECLARE @operator INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'operador@librogrande.test');
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba libro grande');
            INSERT INTO dbo.Products (IDCategory, Name, IsActive) VALUES (SCOPE_IDENTITY(), N'Prueba libro grande', 0);
            INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES (SCOPE_IDENTITY(), N'LIBRO-GRANDE', 5.00);
            DECLARE @variant INT = SCOPE_IDENTITY();
            ;WITH n AS (SELECT TOP ({Movements}) i = ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser, CreatedAt)
            SELECT @variant, 1, 1, i, N'carga de volumen', @operator, DATEADD(MINUTE, i, '2026-01-01') FROM n;
            UPDATE STATISTICS dbo.InventoryMovements;
            """);
        _variant = (int)(await database.QueryAsync("SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'LIBRO-GRANDE'"))[0]["Id"]!;
        _operator = (int)(await database.QueryAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'operador@librogrande.test'"))[0]["Id"]!;
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    // Las lecturas de las sentencias que tocaron el libro desde que se vació la caché de planes
    private async Task<(long Reads, long Milliseconds)> CostOfTheLedgerAsync()
    {
        var statements = await database.QueryAsync("""
            -- El servidor es de todas las clases. Pedir el texto de una sentencia de una base que otra clase está restaurando o borrando
            -- falla con el error 952, así que primero se apartan las de esta base y solo de ellas se lee el texto, en dos pasos
            DECLARE @own TABLE (SqlHandle VARBINARY(64), Reads BIGINT, Microseconds BIGINT);
            INSERT @own
            SELECT s.sql_handle, s.total_logical_reads, s.total_elapsed_time
            FROM sys.dm_exec_query_stats AS s CROSS APPLY sys.dm_exec_plan_attributes(s.plan_handle) AS a
            WHERE a.attribute = N'dbid' AND CAST(a.value AS INT) = DB_ID();

            SELECT s.Reads, s.Microseconds
            FROM @own AS s CROSS APPLY sys.dm_exec_sql_text(s.SqlHandle) AS t
            WHERE t.text LIKE N'%InventoryMovements%' AND t.text NOT LIKE N'%dm_exec_query_stats%';
            """);
        return (statements.Sum(statement => (long)statement["Reads"]!), statements.Sum(statement => (long)statement["Microseconds"]!) / 1000);
    }

    [Theory]
    // La primera página, un rango de fechas y una página profunda
    [InlineData("first page", null, null, 1)]
    [InlineData("a range of dates", "2026-01-10", "2026-01-20", 1)]
    [InlineData("page 1000", null, null, 1000)]
    public async Task A_page_of_a_long_ledger_reads_no_more_than_the_retired_procedure(string name, string? from, string? to, int number)
    {
        await database.ExecuteAsync("DBCC FREEPROCCACHE");
        var dates = from is null ? "" : $", @From = '{from}', @To = '{to}'";
        await database.ExecuteAsync($"EXEC dbo.SP_Inventory_GetLedger @IDVariant = {_variant}, @PageNumber = {number}{dates}");
        var before = await CostOfTheLedgerAsync();
        await database.ExecuteAsync("DBCC FREEPROCCACHE");
        var filter = from is null ? "" : $"&from={from}T00:00:00Z&to={to}T00:00:00Z";
        var token = TestTokens.Sign("Operator", _operator.ToString(CultureInfo.InvariantCulture));

        var page = await ApiClient.GetAsync(database, $"/api/v1/admin/inventory/ledger?variant={_variant}&page={number}{filter}", token);

        page.Status.ShouldBe(HttpStatusCode.OK);
        page.Body!["items"]!.AsArray().Count.ShouldBe(20);
        var after = await CostOfTheLedgerAsync();
        TestContext.Current.TestOutputHelper!.WriteLine($"MEASURE {name}: procedure {before.Reads} reads {before.Milliseconds} ms, .NET {after.Reads} reads {after.Milliseconds} ms");
        after.Reads.ShouldBeLessThanOrEqualTo(before.Reads, name);
        // El segundo que pide el enunciado para sus listados (docs/operations/performance.md)
        after.Milliseconds.ShouldBeLessThan(1000, name);
    }
}
