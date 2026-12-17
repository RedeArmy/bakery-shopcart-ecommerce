// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El alta, la edición y la baja de categorías. Responden y dejan la base como los procedimientos <c>SP_Categories_*</c> que
/// reemplazan (bitácora incluida), con sus códigos de error.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class CategoryAdministrationTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/categories";

    private const string Cleanup = """
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba cat%';
        UPDATE dbo.Categories SET IDParentCategory = NULL WHERE Name LIKE N'Prueba cat%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba cat%';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-cat-%';
        """;

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@categorias.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@categorias.test', N'x', N'Admin de categorias');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@categorias.test';
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@categorias.test'"))[0]["IDUser"]!;
        // La bitácora no se puede borrar: cada prueba mira solo lo que ella escribió
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private static string Body(string name, int? parent = null, string? description = "Detalle") =>
        new JsonObject { ["name"] = name, ["description"] = description, ["parentId"] = parent }.ToJsonString();

    private Task<ApiWriteResponse> CreateAsync(string body) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body, $"prueba-cat-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> UpdateAsync(int id, string body) =>
        ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, body);

    private Task<ApiWriteResponse> DeactivateAsync(int id) =>
        ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

    private async Task<int> CreatedIdAsync(string name, int? parent = null)
    {
        var reply = await CreateAsync(Body(name, parent));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idCategory"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string Message(ApiWriteResponse reply) => reply.Body!["error"]!["message"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Categories WHERE IDCategory = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Categories' AND EntityName = N'Category' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    [Theory]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    [InlineData("DELETE", "/1")]
    public async Task Only_an_administrator_can_write(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("Prueba cat"));
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), Body("Prueba cat"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        await database.ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE Email = N'admin@categorias.test'");

        var reply = await CreateAsync(Body("Prueba cat sin permiso"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Categories WHERE Name = N'Prueba cat sin permiso'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_a_category_and_records_it_like_the_stored_procedure_does()
    {
        var parent = await CreatedIdAsync("Prueba cat padre");

        var reply = await CreateAsync(Body("  Prueba cat hija  ", parent, "   "));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_Categories_Create @IDActor = @user, @Name = N'Prueba cat del procedimiento', @Description = N'   ', @IDParentCategory = @parent, @IDCategory = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator), ("@parent", parent));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idCategory"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["Name"].ShouldBe("Prueba cat hija");
        row["Description"].ShouldBeNull();
        row["IDParentCategory"].ShouldBe(parent);
        row["IsActive"].ShouldBe(true);

        var mine = (await AuditAsync(id))[0];
        var theirs = (await AuditAsync((int)byProcedure[0]["Id"]!))[0];
        mine["Action"].ShouldBe(theirs["Action"]);
        mine["IDUser"].ShouldBe(_administrator);
        var expected = JsonNode.Parse((string)theirs["NewValue"]!)!.AsObject();
        expected["IDCategory"] = id;
        expected["Name"] = "Prueba cat hija";
        Oracle.SameJson(JsonNode.Parse((string)mine["NewValue"]!), expected).ShouldBeTrue($"{mine["NewValue"]} / {theirs["NewValue"]}");
    }

    [Theory]
    [InlineData("""{}""", "name")]
    [InlineData("""{"name":"   "}""", "name")]
    [InlineData("""{"name":"Prueba cat","description":7}""", "description")]
    [InlineData("""{"name":"Prueba cat","parentId":0}""", "parentId")]
    [InlineData("""{"name":"Prueba cat","parentId":1.5}""", "parentId")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
    }

    [Fact]
    public async Task A_name_is_unique_also_against_a_deactivated_category()
    {
        var id = await CreatedIdAsync("Prueba cat repetida");
        var other = await CreatedIdAsync("Prueba cat otra");
        await DeactivateAsync(id);

        var created = await CreateAsync(Body("PRUEBA CAT REPETIDA"));
        var renamed = await UpdateAsync(other, Body("Prueba cat repetida"));

        created.Status.ShouldBe(HttpStatusCode.Conflict);
        renamed.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(created).ShouldBe("CONFLICT");
        OpenApiContract.Load().Check("POST", Path, 409, created.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_parent_must_exist_and_be_active()
    {
        var inactive = await CreatedIdAsync("Prueba cat inactiva");
        var child = await CreatedIdAsync("Prueba cat suelta");
        await DeactivateAsync(inactive);

        var unknown = await CreateAsync(Body("Prueba cat huerfana", 999999));
        var underInactive = await UpdateAsync(child, Body("Prueba cat suelta", inactive));

        unknown.Status.ShouldBe(HttpStatusCode.NotFound);
        underInactive.Status.ShouldBe(HttpStatusCode.NotFound);
        Message(underInactive).ShouldBe("Parent category not found.");
    }

    [Fact]
    public async Task A_category_cannot_end_up_under_itself_or_a_descendant()
    {
        var root = await CreatedIdAsync("Prueba cat raiz");
        var middle = await CreatedIdAsync("Prueba cat media", root);
        var leaf = await CreatedIdAsync("Prueba cat hoja", middle);

        var itself = await UpdateAsync(root, Body("Prueba cat raiz", root));
        var descendant = await UpdateAsync(root, Body("Prueba cat raiz", leaf));

        itself.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        descendant.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Message(descendant).ShouldBe("A category cannot be its own ancestor.");
        (await RowAsync(root))["IDParentCategory"].ShouldBeNull();
    }

    [Fact]
    public async Task Editing_records_what_changed_and_saving_the_same_data_records_nothing()
    {
        var parent = await CreatedIdAsync("Prueba cat destino");
        var id = await CreatedIdAsync("Prueba cat original");

        var changed = await UpdateAsync(id, Body("Prueba cat editada", parent));
        var same = await UpdateAsync(id, Body("Prueba cat editada", parent));

        changed.Status.ShouldBe(HttpStatusCode.OK);
        same.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, changed.Body).ShouldBeEmpty();
        var entries = await AuditAsync(id);
        entries.Count(entry => (string)entry["Action"]! == "Update").ShouldBe(1);
        JsonNode.Parse((string)entries[^1]["PreviousValue"]!)!["Name"]!.GetValue<string>().ShouldBe("Prueba cat original");
        JsonNode.Parse((string)entries[^1]["NewValue"]!)!["IDParentCategory"]!.GetValue<int>().ShouldBe(parent);
    }

    [Fact]
    public async Task A_category_with_active_content_stays_and_an_empty_one_is_deactivated_once()
    {
        var withChild = await CreatedIdAsync("Prueba cat con hija");
        var child = await CreatedIdAsync("Prueba cat la hija", withChild);
        var withProduct = await CreatedIdAsync("Prueba cat con producto");
        await database.ExecuteAsync($"INSERT INTO dbo.Products (IDCategory, Name) VALUES ({withProduct}, N'Prueba cat producto');");

        var parentReply = await DeactivateAsync(withChild);
        var productReply = await DeactivateAsync(withProduct);
        var first = await DeactivateAsync(child);
        var second = await DeactivateAsync(child);

        parentReply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        productReply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        OpenApiContract.Load().Check("DELETE", $"{Path}/{child}", 200, second.Body).ShouldBeEmpty();
        (await AuditAsync(child)).Count(entry => (string)entry["Action"]! == "Deactivate").ShouldBe(1);
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound)]
    [InlineData("0", HttpStatusCode.BadRequest)]
    [InlineData("abc", HttpStatusCode.BadRequest)]
    public async Task Cannot_change_what_does_not_exist(string id, HttpStatusCode status)
    {
        var edit = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Prueba cat nada"));
        var removal = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        edit.Status.ShouldBe(status);
        removal.Status.ShouldBe(status);
    }

    [Theory]
    [InlineData("UPDATE dbo.Categories SET IsActive = IsActive", true)]
    [InlineData("DELETE FROM dbo.Categories", false)]
    [InlineData("UPDATE dbo.Products SET IsActive = IsActive", false)]
    public async Task The_application_account_writes_categories_but_deletes_none(string statement, bool allowed)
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
