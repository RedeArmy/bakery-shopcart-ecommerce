// Datos de sucursales en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las escrituras de <c>/api/v1/admin/branches</c>: responden y dejan la base como los procedimientos <c>SP_Branches_*</c> que
/// reemplazan (bitácora incluida), con los códigos de error de Express.
/// </summary>
[Trait("Category", "Database")]
public sealed class BranchAdministrationTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/branches";

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            DELETE FROM dbo.Orders; DELETE FROM dbo.Branches;
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@sucursales.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@sucursales.test', N'x', N'Admin de sucursales');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@sucursales.test';
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@sucursales.test'"))[0]["IDUser"]!;
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Body(string name, string? phone = "22223333", string? hours = "L-V 8:00-17:00") =>
        new JsonObject
        {
            ["name"] = name,
            ["line1"] = "6a avenida 10-20",
            ["municipality"] = "Guatemala",
            ["department"] = "Guatemala",
            ["phone"] = phone,
            ["openingHours"] = hours,
        }.ToJsonString();

    private static string NewKey() => $"prueba-{Guid.NewGuid():N}";

    private Task<ApiWriteResponse> CreateAsync(string body) => ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body, NewKey());

    private async Task<int> CreatedIdAsync(string name)
    {
        var reply = await CreateAsync(Body(name));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idBranch"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Branches WHERE IDBranch = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Branches' AND EntityName = N'Branch' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    // El JSON de la bitácora sin el identificador ni el nombre, que son distintos en la sucursal creada por cada camino
    private static JsonObject Comparable(object? json)
    {
        var parsed = JsonNode.Parse((string)json!)!.AsObject();
        parsed.Remove("IDBranch");
        parsed.Remove("Name");
        return parsed;
    }

    [Theory]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    [InlineData("DELETE", "/1")]
    public async Task Only_an_administrator_can_write(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("Centro"), key: NewKey());
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), Body("Centro"), NewKey());

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_token_of_an_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        await database.ExecuteAsync("UPDATE dbo.Users SET IDRole = 1 WHERE Email = N'admin@sucursales.test'");

        var reply = await CreateAsync(Body("Centro"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await database.QueryAsync("SELECT IDBranch FROM dbo.Branches")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_the_branch_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("  Centro  ", phone: "   ", hours: null));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_Branches_Create @IDActor = @user, @Name = N'Norte', @Line1 = N'6a avenida 10-20', @Municipality = N'Guatemala', @Department = N'Guatemala', @Phone = N'   ', @IDBranch = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idBranch"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["Name"].ShouldBe("Centro");
        row["Phone"].ShouldBeNull();
        row["OpeningHours"].ShouldBeNull();
        row["IsActive"].ShouldBe(true);
        row["CreatedAt"].ShouldNotBeNull();

        var mine = (await AuditAsync(id))[0];
        var theirs = (await AuditAsync((int)byProcedure[0]["Id"]!))[0];
        mine["Action"].ShouldBe(theirs["Action"]);
        mine["IDUser"].ShouldBe(_administrator);
        Oracle.SameJson(Comparable(mine["NewValue"]), Comparable(theirs["NewValue"])).ShouldBeTrue($"{mine["NewValue"]} / {theirs["NewValue"]}");
    }

    [Theory]
    [InlineData("""{"line1":"x","municipality":"x","department":"x"}""", "name")]
    [InlineData("""{"name":"   ","line1":"x","municipality":"x","department":"x"}""", "name")]
    [InlineData("""{"name":"x","municipality":"x","department":"x"}""", "line1")]
    [InlineData("""{"name":"x","line1":"x","municipality":"x","department":"x","phone":"123456789012345678901"}""", "phone")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
        OpenApiContract.Load().Check("POST", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_active_name_cannot_be_repeated_but_a_deactivated_one_can()
    {
        var centro = await CreatedIdAsync("Centro");
        var norte = await CreatedIdAsync("Norte");

        var created = await CreateAsync(Body("CENTRO"));
        var renamed = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{norte}", Token, Body("centro"));
        await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{centro}", Token);
        var afterDeactivation = await CreateAsync(Body("Centro"));

        created.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(created).ShouldBe("BRANCH_NAME_IN_USE");
        renamed.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(renamed).ShouldBe("BRANCH_NAME_IN_USE");
        OpenApiContract.Load().Check("POST", Path, 409, created.Body).ShouldBeEmpty();
        afterDeactivation.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Edits_the_branch_keeping_what_was_there_in_the_audit_log()
    {
        var id = await CreatedIdAsync("Centro");

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Centro histórico", phone: null));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, reply.Body).ShouldBeEmpty();
        var row = await RowAsync(id);
        row["Name"].ShouldBe("Centro histórico");
        row["Phone"].ShouldBeNull();
        row["UpdatedAt"].ShouldNotBeNull();
        var last = (await AuditAsync(id))[^1];
        last["Action"].ShouldBe("Update");
        JsonNode.Parse((string)last["PreviousValue"]!)!["Name"]!.GetValue<string>().ShouldBe("Centro");
        JsonNode.Parse((string)last["NewValue"]!)!["Name"]!.GetValue<string>().ShouldBe("Centro histórico");
    }

    [Fact]
    public async Task A_deactivated_branch_cannot_be_edited_and_deactivating_it_again_records_nothing()
    {
        var id = await CreatedIdAsync("Centro");

        var first = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);
        var second = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);
        var edit = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Otra"));

        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Status.ShouldBe(HttpStatusCode.OK);
        second.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        OpenApiContract.Load().Check("DELETE", $"{Path}/{id}", 200, second.Body).ShouldBeEmpty();
        edit.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(edit).ShouldBe("BRANCH_INACTIVE");
        (await RowAsync(id))["IsActive"].ShouldBe(false);
        (await AuditAsync(id)).Count(entry => (string)entry["Action"]! == "Deactivate").ShouldBe(1);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public async Task Cannot_close_a_branch_while_an_order_waits_for_it(int status, bool closes)
    {
        var id = await CreatedIdAsync("Centro");
        var paidAt = status is 1 or 6 ? "NULL" : "SYSUTCDATETIME()";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Orders (OrderNumber, IDUser, IDOrderStatus, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total,
                                    TaxableBase, Vat, PaidAt, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress)
            VALUES (N'PED-SUC-{id}-{status}', {_administrator}, {status}, CAST(SYSUTCDATETIME() AS DATE), 112, 0, 0, 112, 100, 12,
                    {paidAt}, N'Pickup', {id}, N'Centro', N'6a avenida');
            """);

        var reply = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        reply.Status.ShouldBe(closes ? HttpStatusCode.OK : HttpStatusCode.UnprocessableEntity);
        if (!closes)
        {
            Code(reply).ShouldBe("BRANCH_HAS_OPEN_ORDERS");
        }

        (await RowAsync(id))["IsActive"].ShouldBe(!closes);
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("0", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Cannot_change_what_does_not_exist(string id, HttpStatusCode status, string code)
    {
        var edit = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Otra"));
        var removal = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        edit.Status.ShouldBe(status);
        removal.Status.ShouldBe(status);
        Code(edit).ShouldBe(code);
        Code(removal).ShouldBe(code);
    }

    [Theory]
    [InlineData("DELETE FROM dbo.Branches")]
    [InlineData("UPDATE dbo.Branches SET CreatedAt = CreatedAt")]
    public async Task The_application_account_cannot_write_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
