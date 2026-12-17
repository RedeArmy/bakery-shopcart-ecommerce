// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El alta, la edición y la baja de productos. Responden y dejan la base como los procedimientos <c>SP_Products_*</c> que
/// reemplazan (bitácora incluida), con sus códigos de error.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class ProductAdministrationTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/products";

    private const string Cleanup = """
        DELETE FROM dbo.Variants WHERE IDProduct IN (SELECT IDProduct FROM dbo.Products WHERE Name LIKE N'Prueba prod%');
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba prod%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba prod%';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-prod-%';
        """;

    private int _administrator;
    private int _category;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@productos.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@productos.test', N'x', N'Admin de productos');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@productos.test';
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba prod categoria');
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@productos.test'"))[0]["IDUser"]!;
        _category = (int)(await database.QueryAsync("SELECT IDCategory FROM dbo.Categories WHERE Name = N'Prueba prod categoria'"))[0]["IDCategory"]!;
        // La bitácora no se puede borrar: cada prueba mira solo lo que ella escribió
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private string Body(string name, int? category = null, int leadTimeDays = 2, string? description = "Detalle", string? rowVersion = null)
    {
        var body = new JsonObject
        {
            ["categoryId"] = category ?? _category,
            ["name"] = name,
            ["description"] = description,
            ["leadTimeDays"] = leadTimeDays,
        };
        if (rowVersion is not null)
        {
            body["rowVersion"] = rowVersion;
        }

        return body.ToJsonString();
    }

    private Task<ApiWriteResponse> CreateAsync(string body) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body, $"prueba-prod-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> UpdateAsync(int id, string body) =>
        ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, body);

    private Task<ApiWriteResponse> DeactivateAsync(int id) =>
        ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

    private async Task<int> CreatedIdAsync(string name)
    {
        var reply = await CreateAsync(Body(name));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idProduct"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Products WHERE IDProduct = @id", ("@id", id)))[0];

    private async Task<string> VersionAsync(int id) => Convert.ToBase64String((byte[])(await RowAsync(id))["RowVer"]!);

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Products' AND EntityName = N'Product' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    [Theory]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    [InlineData("DELETE", "/1")]
    public async Task Only_an_administrator_can_write(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("Prueba prod"));
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), Body("Prueba prod"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        await database.ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE Email = N'admin@productos.test'");

        var reply = await CreateAsync(Body("Prueba prod sin permiso"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Products WHERE Name = N'Prueba prod sin permiso'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_a_product_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("  Prueba prod pastel  ", description: "   "));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_Products_Create @IDActor = @user, @IDCategory = @category, @Name = N'Prueba prod del procedimiento', @Description = N'   ', @LeadTimeDays = 2, @IDProduct = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator), ("@category", _category));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idProduct"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["Name"].ShouldBe("Prueba prod pastel");
        row["Description"].ShouldBeNull();
        row["LeadTimeDays"].ShouldBe((byte)2);
        row["IsActive"].ShouldBe(true);

        var mine = (await AuditAsync(id))[0];
        var theirs = (await AuditAsync((int)byProcedure[0]["Id"]!))[0];
        mine["Action"].ShouldBe(theirs["Action"]);
        mine["IDUser"].ShouldBe(_administrator);
        var expected = JsonNode.Parse((string)theirs["NewValue"]!)!.AsObject();
        expected["IDProduct"] = id;
        expected["Name"] = "Prueba prod pastel";
        Oracle.SameJson(JsonNode.Parse((string)mine["NewValue"]!), expected).ShouldBeTrue($"{mine["NewValue"]} / {theirs["NewValue"]}");
    }

    [Theory]
    [InlineData("""{"name":"Prueba prod"}""", "categoryId")]
    [InlineData("""{"categoryId":1,"name":"  "}""", "name")]
    [InlineData("""{"categoryId":1,"name":"Prueba prod","leadTimeDays":256}""", "leadTimeDays")]
    [InlineData("""{"categoryId":1,"name":"Prueba prod","leadTimeDays":"2"}""", "leadTimeDays")]
    [InlineData("""{"categoryId":1,"name":"Prueba prod","leadTimeDays":null}""", "leadTimeDays")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
    }

    [Fact]
    public async Task A_product_needs_an_active_category()
    {
        var id = await CreatedIdAsync("Prueba prod movido");

        var created = await CreateAsync(Body("Prueba prod huerfano", 999999));
        var moved = await UpdateAsync(id, Body("Prueba prod movido", 999999));

        created.Status.ShouldBe(HttpStatusCode.NotFound);
        moved.Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_edit_over_a_version_that_changed_is_rejected()
    {
        var id = await CreatedIdAsync("Prueba prod version");
        var read = await VersionAsync(id);

        var first = await UpdateAsync(id, Body("Prueba prod primera", rowVersion: read));
        var late = await UpdateAsync(id, Body("Prueba prod tarde", rowVersion: read));
        var malformed = await UpdateAsync(id, Body("Prueba prod mala", rowVersion: "abc"));
        var without = await UpdateAsync(id, Body("Prueba prod sin version"));

        first.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, first.Body).ShouldBeEmpty();
        late.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(late).ShouldBe("CONFLICT");
        malformed.Status.ShouldBe(HttpStatusCode.BadRequest);
        without.Status.ShouldBe(HttpStatusCode.OK);
        (await RowAsync(id))["Name"].ShouldBe("Prueba prod sin version");
    }

    [Fact]
    public async Task Saving_the_same_data_records_nothing_but_renews_the_version()
    {
        var id = await CreatedIdAsync("Prueba prod igual");
        var read = await VersionAsync(id);

        var reply = await UpdateAsync(id, Body("Prueba prod igual"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await VersionAsync(id)).ShouldNotBe(read);
        (await AuditAsync(id)).Count(entry => (string)entry["Action"]! == "Update").ShouldBe(0);
    }

    [Fact]
    public async Task Retiring_a_product_retires_its_variants_and_is_recorded_once()
    {
        var id = await CreatedIdAsync("Prueba prod retirado");
        await database.ExecuteAsync($"INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES ({id}, N'PRUEBA-PROD-{id}', 10);");

        var first = await DeactivateAsync(id);
        var second = await DeactivateAsync(id);

        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        OpenApiContract.Load().Check("DELETE", $"{Path}/{id}", 200, second.Body).ShouldBeEmpty();
        (await RowAsync(id))["IsActive"].ShouldBe(false);
        (await database.QueryAsync("SELECT IsActive FROM dbo.Variants WHERE IDProduct = @id", ("@id", id)))[0]["IsActive"].ShouldBe(false);
        (await AuditAsync(id)).Count(entry => (string)entry["Action"]! == "Deactivate").ShouldBe(1);
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound)]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    public async Task Cannot_change_what_does_not_exist(string id, HttpStatusCode status)
    {
        var edit = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Prueba prod nada"));
        var removal = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        edit.Status.ShouldBe(status);
        removal.Status.ShouldBe(status);
    }

    [Theory]
    [InlineData("UPDATE dbo.Products SET IsActive = IsActive", true)]
    [InlineData("UPDATE dbo.Variants SET IsActive = IsActive", true)]
    [InlineData("UPDATE dbo.Variants SET Price = Price", false)]
    [InlineData("UPDATE dbo.Variants SET OnHandStock = OnHandStock", false)]
    [InlineData("DELETE FROM dbo.Products", false)]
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
