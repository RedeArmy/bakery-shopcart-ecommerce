// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las entradas, los ajustes y el libro de inventario. Responden y dejan la base como los procedimientos <c>SP_Inventory_*</c> que
/// reemplazan, con sus códigos de error.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class InventoryTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Entries = "/api/v1/admin/inventory/entries";
    private const string Adjustments = "/api/v1/admin/inventory/adjustments";
    private const string Ledger = "/api/v1/admin/inventory/ledger";

    // Las demás clases vacían el catálogo y una variante con movimientos no se puede borrar. El disparador que impide borrar el libro
    // se apaga solo aquí, como administrador de la base de pruebas
    private const string Cleanup = """
        DECLARE @variants TABLE (IDVariant INT);
        INSERT INTO @variants SELECT v.IDVariant FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct WHERE p.Name LIKE N'Prueba inv %';
        DISABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.InventoryMovements WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        UPDATE dbo.Variants SET IDStockVariant = NULL WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        DELETE FROM dbo.Variants WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba inv %';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba inv %';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-inv-%';
        """;

    private int _operator;
    private int _customer;
    private int _variant;
    private int _pack;
    private int _twin;

    private string Token => TestTokens.Sign("Operator", _operator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'operador@inventario.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (2, N'operador@inventario.test', N'x', N'Operador de inventario');
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'cliente@inventario.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente@inventario.test', N'x', N'Cliente de inventario');
            """);
        _operator = await ScalarAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'operador@inventario.test'");
        _customer = await ScalarAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@inventario.test'");
        var suffix = Guid.NewGuid().ToString("N")[..12];
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba inv {suffix}');
            INSERT INTO dbo.Products (IDCategory, Name, IsActive) VALUES (SCOPE_IDENTITY(), N'Prueba inv {suffix}', 0);
            DECLARE @product INT = SCOPE_IDENTITY();
            INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES (@product, N'INV-{suffix}', 5.00);
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant) VALUES (@product, N'INV-{suffix}-6', 25.00, 6, SCOPE_IDENTITY());
            INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES (@product, N'INV-{suffix}-T', 5.00);
            """);
        _variant = await ScalarAsync($"SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'INV-{suffix}'");
        _pack = await ScalarAsync($"SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'INV-{suffix}-6'");
        _twin = await ScalarAsync($"SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'INV-{suffix}-T'");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private async Task<int> ScalarAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private Task<ApiWriteResponse> PostAsync(string path, JsonObject body, string? token = null, string? key = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, path, token ?? Token, body.ToJsonString(), key ?? $"prueba-inv-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> EnterAsync(int variant, int quantity, string reason = "Horneado") =>
        PostAsync(Entries, new JsonObject { ["idVariant"] = variant, ["quantity"] = quantity, ["reason"] = reason });

    private Task<ApiWriteResponse> AdjustAsync(int variant, int newOnHand, string reason = "Conteo") =>
        PostAsync(Adjustments, new JsonObject { ["idVariant"] = variant, ["newOnHand"] = newOnHand, ["reason"] = reason });

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<int> OnHandAsync(int variant) =>
        await ScalarAsync($"SELECT OnHandStock AS Id FROM dbo.Variants WHERE IDVariant = {variant}");

    private Task<IReadOnlyList<Dictionary<string, object?>>> MovementsAsync(int variant) =>
        database.QueryAsync(
            "SELECT IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser, IDOrder FROM dbo.InventoryMovements WHERE IDVariant = @id ORDER BY IDInventoryMovement",
            ("@id", variant));

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int variant) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Stock' AND EntityName = N'Variant' AND EntityKey = @id ORDER BY IDAuditLog",
            ("@id", variant.ToString(CultureInfo.InvariantCulture)));

    [Fact]
    public async Task Moves_the_stock_and_records_it_like_the_stored_procedures_do()
    {
        var entry = await EnterAsync(_variant, 10, "  Horneado  ");
        var count = await AdjustAsync(_variant, 7);
        await database.ExecuteAsync($"""
            DECLARE @id BIGINT;
            EXEC dbo.SP_Inventory_RegisterEntry @IDActor = {_operator}, @IDVariant = {_twin}, @Quantity = 10, @Reason = N'  Horneado  ', @IDMovement = @id OUTPUT;
            EXEC dbo.SP_Inventory_AdjustStock @IDActor = {_operator}, @IDVariant = {_twin}, @NewOnHand = 7, @Reason = N'Conteo', @IDMovement = @id OUTPUT;
            """);

        entry.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Entries, 201, entry.Body).ShouldBeEmpty();
        count.Status.ShouldBe(HttpStatusCode.Created);
        (await OnHandAsync(_variant)).ShouldBe(await OnHandAsync(_twin));
        Oracle.SameJson(Oracle.Rows(await MovementsAsync(_variant)), Oracle.Rows(await MovementsAsync(_twin))).ShouldBeTrue();
        Oracle.SameJson(Oracle.Rows(await AuditAsync(_variant)), Oracle.Rows(await AuditAsync(_twin))).ShouldBeTrue();
    }

    [Fact]
    public async Task A_packaging_moves_the_units_of_the_variant_that_holds_them()
    {
        (await EnterAsync(_pack, 12)).Status.ShouldBe(HttpStatusCode.Created);

        (await OnHandAsync(_variant)).ShouldBe(12);
        (await OnHandAsync(_pack)).ShouldBe(0);
        (await MovementsAsync(_variant)).Count.ShouldBe(1);
        var page = await ApiClient.GetAsync(database, $"{Ledger}?variant={_pack}", Token);
        page.Body!["total"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task Counting_what_was_already_there_records_nothing()
    {
        await EnterAsync(_variant, 3);

        var same = await AdjustAsync(_variant, 3);

        same.Status.ShouldBe(HttpStatusCode.OK);
        same.Body!.AsObject().ContainsKey("idMovement").ShouldBeTrue();
        same.Body["idMovement"].ShouldBeNull();
        (await MovementsAsync(_variant)).Count.ShouldBe(1);
        (await AuditAsync(_variant)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Refuses_what_the_procedures_refused_and_changes_nothing()
    {
        await EnterAsync(_variant, 5);
        await database.ExecuteAsync($"UPDATE dbo.Variants SET ReservedStock = 2 WHERE IDVariant = {_variant}");
        var customer = TestTokens.Sign("Operator", _customer.ToString(CultureInfo.InvariantCulture));

        var below = await AdjustAsync(_variant, 1);
        var tooMuch = await EnterAsync(_variant, int.MaxValue);
        var unknown = await EnterAsync(int.MaxValue, 1);
        // Un token que dice «operador» de una cuenta que no lo es: la segunda línea de defensa
        var notStaff = await PostAsync(Entries, new JsonObject { ["idVariant"] = _variant, ["quantity"] = 1, ["reason"] = "x" }, customer);

        below.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(below).ShouldBe("BUSINESS_RULE_VIOLATION");
        tooMuch.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        unknown.Status.ShouldBe(HttpStatusCode.NotFound);
        Code(unknown).ShouldBe("NOT_FOUND");
        notStaff.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await OnHandAsync(_variant)).ShouldBe(5);
        (await MovementsAsync(_variant)).Count.ShouldBe(1);

        // Lo apartado sí se puede dejar como único stock
        (await AdjustAsync(_variant, 2)).Status.ShouldBe(HttpStatusCode.Created);
        await database.ExecuteAsync($"UPDATE dbo.Variants SET ReservedStock = 0 WHERE IDVariant = {_variant}");
    }

    [Theory]
    [InlineData(Entries, """{"quantity":1,"reason":"x"}""")]
    [InlineData(Entries, """{"idVariant":1,"quantity":0,"reason":"x"}""")]
    [InlineData(Entries, """{"idVariant":1,"quantity":"1","reason":"x"}""")]
    [InlineData(Entries, """{"idVariant":1,"quantity":1,"reason":"   "}""")]
    [InlineData(Adjustments, """{"idVariant":1,"newOnHand":-1,"reason":"x"}""")]
    [InlineData(Adjustments, """{"idVariant":1,"reason":"x"}""")]
    public async Task Rejects_an_invalid_body(string path, string json)
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, path, Token, json, $"prueba-inv-{Guid.NewGuid():N}");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
    }

    [Fact]
    public async Task A_write_needs_its_key_and_repeating_it_does_not_move_the_stock_twice()
    {
        var body = new JsonObject { ["idVariant"] = _variant, ["quantity"] = 4, ["reason"] = "Horneado" };
        var without = await ApiClient.SendAsync(database, HttpMethod.Post, Entries, Token, body.ToJsonString());
        var key = $"prueba-inv-{Guid.NewGuid():N}";

        var first = await PostAsync(Entries, body, key: key);
        var again = await PostAsync(Entries, body, key: key);

        without.Status.ShouldBe(HttpStatusCode.BadRequest);
        again.Replayed.ShouldBeTrue();
        again.Body!.ToJsonString().ShouldBe(first.Body!.ToJsonString());
        (await OnHandAsync(_variant)).ShouldBe(4);
    }

    [Theory]
    [InlineData("GET", Ledger)]
    [InlineData("POST", Entries)]
    [InlineData("POST", Adjustments)]
    public async Task Only_the_staff_can_use_it(string method, string path)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), path);
        var customer = await ApiClient.SendAsync(database, new HttpMethod(method), path, TestTokens.Sign("Customer"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        customer.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Entries_that_arrive_together_add_up()
    {
        var replies = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => EnterAsync(_variant, 1)));

        replies.ShouldAllBe(reply => reply.Status == HttpStatusCode.Created);
        (await OnHandAsync(_variant)).ShouldBe(20);
        (await MovementsAsync(_variant)).Select(row => (int)row["ResultingBalance"]!).ShouldBe(Enumerable.Range(1, 20));
    }

    [Fact]
    public async Task An_adjustment_and_a_reservation_never_leave_more_reserved_than_there_is()
    {
        await EnterAsync(_variant, 10);
        // La reserva de Express aparta con este mismo UPDATE condicional (SP_Inventory_ReserveStock)
        var reserve = $"UPDATE dbo.Variants WITH (UPDLOCK, ROWLOCK) SET ReservedStock = ReservedStock + 1 WHERE IDVariant = {_variant} AND OnHandStock - ReservedStock >= 1";

        for (var round = 0; round < 25; round += 1)
        {
            await database.ExecuteAsync($"UPDATE dbo.Variants SET OnHandStock = 10, ReservedStock = 0 WHERE IDVariant = {_variant}");

            var adjustment = AdjustAsync(_variant, 0);
            await Task.WhenAll([adjustment, .. Enumerable.Range(0, 3).Select(_ => database.ExecuteAsync(reserve))]);

            var row = (await database.QueryAsync($"SELECT OnHandStock, ReservedStock FROM dbo.Variants WHERE IDVariant = {_variant}"))[0];
            var onHand = (int)row["OnHandStock"]!;
            ((int)row["ReservedStock"]!).ShouldBeLessThanOrEqualTo(onHand);
            (await adjustment).Status.ShouldBeOneOf(HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity);
        }

        await database.ExecuteAsync($"UPDATE dbo.Variants SET ReservedStock = 0 WHERE IDVariant = {_variant}");
    }

    [Fact]
    public async Task The_ledger_is_served_like_the_stored_procedure_did()
    {
        await EnterAsync(_variant, 5);
        await AdjustAsync(_variant, 2);
        await EnterAsync(_variant, 1);
        var expected = await database.QueryAsync($"EXEC dbo.SP_Inventory_GetLedger @IDVariant = {_variant}, @PageNumber = 2, @PageSize = 2");

        var page = await ApiClient.GetAsync(database, $"{Ledger}?variant={_variant}&page=2&size=2", Token);

        page.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("GET", Ledger, 200, page.Body).ShouldBeEmpty();
        page.Body!["total"]!.GetValue<int>().ShouldBe(3);
        Oracle.SameJson(page.Body["items"], Oracle.Rows(expected)).ShouldBeTrue($"{page.Body["items"]} / {Oracle.Rows(expected)}");
    }

    [Theory]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData("?variant=0", HttpStatusCode.BadRequest)]
    [InlineData("?variant=1&size=101", HttpStatusCode.BadRequest)]
    [InlineData("?variant=1&from=2026-01-02T00:00:00Z&to=2026-01-01T00:00:00Z", HttpStatusCode.BadRequest)]
    [InlineData("?variant=2147483647", HttpStatusCode.NotFound)]
    public async Task The_ledger_refuses_what_it_cannot_answer(string query, HttpStatusCode expected) =>
        (await ApiClient.GetAsync(database, Ledger + query, Token)).Status.ShouldBe(expected);

    [Theory]
    [InlineData("SELECT IDInventoryMovement, IDVariant FROM dbo.InventoryMovements")]
    [InlineData("SELECT IDInventoryMovementType, Name FROM dbo.InventoryMovementTypes")]
    [InlineData("UPDATE dbo.Variants SET OnHandStock = OnHandStock WHERE 1 = 0")]
    public async Task The_application_account_can_keep_the_ledger(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("UPDATE dbo.Variants SET ReservedStock = 0 WHERE 1 = 0")]
    [InlineData("UPDATE dbo.InventoryMovements SET Quantity = 1 WHERE 1 = 0")]
    [InlineData("DELETE FROM dbo.InventoryMovements WHERE 1 = 0")]
    public async Task The_application_account_cannot_touch_what_is_reserved_nor_rewrite_the_ledger(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
