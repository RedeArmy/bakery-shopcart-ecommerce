// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El alta, la edición y el cambio de precio de las variantes. Responden y dejan la base como los procedimientos
/// <c>SP_Variants_*</c> que reemplazan (bitácora incluida), con sus códigos de error.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class VariantAdministrationTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/variants";

    private const string Cleanup = """
        DECLARE @variants TABLE (IDVariant INT);
        INSERT INTO @variants SELECT v.IDVariant FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct WHERE p.Name LIKE N'Prueba var%';
        DELETE FROM dbo.VariantAttributes WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        UPDATE dbo.Variants SET IDStockVariant = NULL WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        DELETE FROM dbo.Variants WHERE IDVariant IN (SELECT IDVariant FROM @variants);
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba var%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba var%';
        DELETE FROM dbo.Attributes WHERE Name LIKE N'Prueba var%';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-var-%';
        """;

    private int _administrator;
    private int _product;
    private int _retired;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@variantes.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@variantes.test', N'x', N'Admin de variantes');
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba var categoria');
            DECLARE @category INT = SCOPE_IDENTITY();
            INSERT INTO dbo.Products (IDCategory, Name) VALUES (@category, N'Prueba var producto');
            INSERT INTO dbo.Products (IDCategory, Name, IsActive) VALUES (@category, N'Prueba var retirado', 0);
            """);
        _administrator = await ScalarAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'admin@variantes.test'");
        _product = await ScalarAsync("SELECT IDProduct AS Id FROM dbo.Products WHERE Name = N'Prueba var producto'");
        _retired = await ScalarAsync("SELECT IDProduct AS Id FROM dbo.Products WHERE Name = N'Prueba var retirado'");
        // La bitácora no se puede borrar: cada prueba mira solo lo que ella escribió
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private async Task<int> ScalarAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private JsonObject NewVariant(string sku, int? product = null, string price = "12.50") => new()
    {
        ["productId"] = product ?? _product,
        ["sku"] = sku,
        ["price"] = price,
    };

    private static JsonArray Attributes(params (string Name, string Value)[] pairs) =>
        new([.. pairs.Select(pair => (JsonNode)new JsonObject { ["name"] = pair.Name, ["value"] = pair.Value })]);

    private Task<ApiWriteResponse> CreateAsync(JsonObject body) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body.ToJsonString(), $"prueba-var-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> UpdateAsync(int id, string sku, bool isActive = true, JsonArray? attributes = null)
    {
        var body = new JsonObject { ["sku"] = sku, ["isActive"] = isActive };
        if (attributes is not null)
        {
            body["attributes"] = attributes;
        }

        return ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, body.ToJsonString());
    }

    private Task<ApiWriteResponse> PriceAsync(int id, string price) =>
        ApiClient.SendAsync(
            database, HttpMethod.Patch, $"{Path}/{id}/price", Token, new JsonObject { ["price"] = price }.ToJsonString(), $"prueba-var-{Guid.NewGuid():N}");

    private async Task<int> CreatedIdAsync(string sku, params (string Name, string Value)[] attributes)
    {
        var body = NewVariant(sku);
        body["attributes"] = Attributes(attributes);
        var reply = await CreateAsync(body);
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idVariant"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Variants WHERE IDVariant = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(string module, int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = @module AND EntityName = N'Variant' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@module", module), ("@id", id.ToString(CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    private static void ShouldMatch(object? mine, object? theirs, params (string Key, JsonNode Value)[] replaced)
    {
        var expected = JsonNode.Parse((string)theirs!)!.AsObject();
        foreach (var (key, value) in replaced)
        {
            expected[key] = value;
        }

        Oracle.SameJson(JsonNode.Parse((string)mine!), expected).ShouldBeTrue($"{mine} / {theirs}");
    }

    [Theory]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    [InlineData("PATCH", "/1/price")]
    public async Task Only_an_administrator_can_write(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: "{}");
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), "{}");

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Creates_edits_and_reprices_a_variant_recording_it_like_the_stored_procedures_do()
    {
        var body = NewVariant("  PRUEBA-VAR-A  ");
        body["attributes"] = Attributes(("Prueba var talla", "M"), ("Prueba var color", "Rojo"));
        var created = await CreateAsync(body);
        var other = (int)(await database.QueryAsync(
            """DECLARE @id INT; EXEC dbo.SP_Variants_Create @IDActor = @user, @IDProduct = @product, @SKU = N'PRUEBA-VAR-B', @Price = 12.50, @Attributes = N'[{"name":"Prueba var talla","value":"M"},{"name":"Prueba var color","value":"Rojo"}]', @IDVariant = @id OUTPUT; SELECT @id AS Id;""",
            ("@user", _administrator), ("@product", _product)))[0]["Id"]!;

        created.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, created.Body).ShouldBeEmpty();
        var id = created.Body!["idVariant"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["SKU"].ShouldBe("PRUEBA-VAR-A");
        row["OnHandStock"].ShouldBe(0);
        row["IsActive"].ShouldBe(true);
        ShouldMatch((await AuditAsync("Products", id))[0]["NewValue"], (await AuditAsync("Products", other))[0]["NewValue"], ("IDVariant", id), ("SKU", "PRUEBA-VAR-A"));

        var edited = await UpdateAsync(id, "PRUEBA-VAR-A2", false, Attributes(("Prueba var talla", "L")));
        await database.ExecuteAsync(
            $"""EXEC dbo.SP_Variants_Update @IDActor = {_administrator}, @IDVariant = {other}, @SKU = N'PRUEBA-VAR-B2', @IsActive = 0, @Attributes = N'[{"{"}"name":"Prueba var talla","value":"L"{"}"}]';""");

        edited.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, edited.Body).ShouldBeEmpty();
        var mine = (await AuditAsync("Products", id))[1];
        var theirs = (await AuditAsync("Products", other))[1];
        ShouldMatch(mine["PreviousValue"], theirs["PreviousValue"], ("IDVariant", id), ("SKU", "PRUEBA-VAR-A"));
        ShouldMatch(mine["NewValue"], theirs["NewValue"], ("IDVariant", id), ("SKU", "PRUEBA-VAR-A2"));

        var repriced = await PriceAsync(id, "15.00");
        await database.ExecuteAsync($"EXEC dbo.SP_Variants_ChangePrice @IDActor = {_administrator}, @IDVariant = {other}, @NewPrice = 15.00;");

        repriced.Status.ShouldBe(HttpStatusCode.OK);
        repriced.Body!["price"]!.GetValue<string>().ShouldBe("15.00");
        OpenApiContract.Load().Check("PATCH", $"{Path}/{id}/price", 200, repriced.Body).ShouldBeEmpty();
        var price = (await AuditAsync("Prices", id))[0];
        var reference = (await AuditAsync("Prices", other))[0];
        ShouldMatch(price["PreviousValue"], reference["PreviousValue"]);
        ShouldMatch(price["NewValue"], reference["NewValue"]);
    }

    [Fact]
    public async Task Repeating_the_same_data_records_nothing_and_leaves_the_attributes_alone()
    {
        var id = await CreatedIdAsync("PRUEBA-VAR-IGUAL", ("Prueba var talla", "M"));

        var edit = await UpdateAsync(id, "PRUEBA-VAR-IGUAL");
        var price = await PriceAsync(id, "12.50");

        edit.Status.ShouldBe(HttpStatusCode.OK);
        price.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditAsync("Products", id)).Count.ShouldBe(1);
        (await AuditAsync("Prices", id)).ShouldBeEmpty();
        (await database.QueryAsync("SELECT Value FROM dbo.VariantAttributes WHERE IDVariant = @id", ("@id", id))).Count.ShouldBe(1);

        (await UpdateAsync(id, "PRUEBA-VAR-IGUAL", attributes: [])).Status.ShouldBe(HttpStatusCode.OK);
        (await database.QueryAsync("SELECT Value FROM dbo.VariantAttributes WHERE IDVariant = @id", ("@id", id))).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{"sku":"A","price":"1.00"}""", "productId")]
    [InlineData("""{"productId":1,"sku":" ","price":"1.00"}""", "sku")]
    [InlineData("""{"productId":1,"sku":"A","price":1.00}""", "price")]
    [InlineData("""{"productId":1,"sku":"A","price":"1.5"}""", "price")]
    [InlineData("""{"productId":1,"sku":"A","price":"1.00","unitsPerPack":0}""", "unitsPerPack")]
    [InlineData("""{"productId":1,"sku":"A","price":"1.00","attributes":[{"name":"Talla"}]}""", "attributes.0.value")]
    [InlineData("""{"productId":1,"sku":"A","price":"1.00","attributes":{}}""", "attributes")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(JsonNode.Parse(body)!.AsObject());

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
    }

    [Fact]
    public async Task Rejects_what_the_stored_procedures_rejected_and_writes_nothing()
    {
        var first = await CreatedIdAsync("PRUEBA-VAR-UNO");
        var second = await CreatedIdAsync("PRUEBA-VAR-DOS");
        var repeated = NewVariant("PRUEBA-VAR-REPETIDO");
        repeated["attributes"] = Attributes(("Prueba var talla", "M"), ("PRUEBA VAR TALLA", "L"));

        (await CreateAsync(NewVariant("prueba-var-uno"))).Status.ShouldBe(HttpStatusCode.Conflict);
        (await UpdateAsync(second, "PRUEBA-VAR-UNO")).Status.ShouldBe(HttpStatusCode.Conflict);
        Code(await CreateAsync(repeated)).ShouldBe("INVALID_PARAMETER");
        Code(await CreateAsync(NewVariant("PRUEBA-VAR-GRATIS", price: "0.00"))).ShouldBe("INVALID_PARAMETER");
        Code(await PriceAsync(first, "0.00")).ShouldBe("INVALID_PARAMETER");
        (await CreateAsync(NewVariant("PRUEBA-VAR-SIN", 999999))).Status.ShouldBe(HttpStatusCode.NotFound);
        Code(await CreateAsync(NewVariant("PRUEBA-VAR-RETIRADO", _retired))).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await UpdateAsync(999999, "PRUEBA-VAR-NADA")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PriceAsync(999999, "1.00")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await database.QueryAsync("SELECT SKU FROM dbo.Variants WHERE IDProduct = @id", ("@id", _product))).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_pack_takes_the_stock_of_a_variant_of_its_product_that_holds_its_own()
    {
        var unit = await CreatedIdAsync("PRUEBA-VAR-UNIDAD");
        var bag = NewVariant("PRUEBA-VAR-BOLSA");
        bag["unitsPerPack"] = 6;
        bag["stockVariantId"] = unit;

        var created = await CreateAsync(bag);
        var chained = NewVariant("PRUEBA-VAR-CADENA");
        chained["stockVariantId"] = created.Body!["idVariant"]!.GetValue<int>();

        created.Status.ShouldBe(HttpStatusCode.Created);
        (await RowAsync(created.Body["idVariant"]!.GetValue<int>()))["IDStockHolder"].ShouldBe(unit);
        Code(await CreateAsync(chained)).ShouldBe("BUSINESS_RULE_VIOLATION");
    }

    [Fact]
    public async Task A_variant_of_a_retired_product_cannot_be_activated()
    {
        await database.ExecuteAsync($"INSERT INTO dbo.Variants (IDProduct, SKU, Price, IsActive) VALUES ({_retired}, N'PRUEBA-VAR-OCULTA', 1, 0);");
        var id = await ScalarAsync("SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'PRUEBA-VAR-OCULTA'");

        var reply = await UpdateAsync(id, "PRUEBA-VAR-OCULTA");

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await RowAsync(id))["IsActive"].ShouldBe(false);
    }

    [Theory]
    [InlineData("UPDATE dbo.Variants SET SKU = SKU, Price = Price", true)]
    [InlineData("UPDATE dbo.Variants SET OnHandStock = OnHandStock", false)]
    [InlineData("UPDATE dbo.Variants SET ReservedStock = ReservedStock", false)]
    [InlineData("DELETE FROM dbo.Variants", false)]
    [InlineData("DELETE FROM dbo.Attributes", false)]
    public async Task The_application_account_writes_only_what_these_changes_need(string statement, bool allowed)
    {
        var error = await database.AsApplicationAsync(statement);

        if (allowed)
        {
            error.ShouldBeNull();
        }
        else
        {
            error.ShouldNotBeNull().ShouldContain("denied");
        }
    }
}
