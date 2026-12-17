// Nombres de bancos y de personas en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>/api/v1/admin/bank-accounts</c>: responde y deja la base como los procedimientos <c>SP_BankAccounts_*</c> que reemplaza
/// (bitácora incluida), con los códigos de error y la idempotencia de Express.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class BankAccountAdministrationTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/bank-accounts";

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            DELETE FROM dbo.BankAccounts WHERE BankName LIKE N'Prueba%';
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@cuentas.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@cuentas.test', N'x', N'Admin de cuentas');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@cuentas.test';
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@cuentas.test'"))[0]["IDUser"]!;
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Body(string bank, string number = "001-1", string type = "Checking", string? instructions = "Enviar la boleta") =>
        new JsonObject
        {
            ["bankName"] = bank,
            ["accountType"] = type,
            ["accountNumber"] = number,
            ["holderName"] = "Pastelería",
            ["instructions"] = instructions,
        }.ToJsonString();

    private static string NewKey() => $"prueba-{Guid.NewGuid():N}";

    private Task<ApiWriteResponse> CreateAsync(string body) => ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body, NewKey());

    private async Task<int> CreatedIdAsync(string bank, string number = "001-1")
    {
        var reply = await CreateAsync(Body(bank, number));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idBankAccount"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.BankAccounts WHERE IDBankAccount = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Payments' AND EntityName = N'BankAccount' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    [Fact]
    public async Task Lists_what_the_stored_procedure_lists_including_the_deactivated_ones()
    {
        var id = await CreatedIdAsync("Prueba banco inactivo");
        await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token,
            """{"bankName":"Prueba banco inactivo","accountType":"Savings","accountNumber":"001-1","holderName":"Otra","isActive":false}""");

        var reply = await ApiClient.GetAsync(database, Path, Token);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var expected = Oracle.Rows(await database.QueryAsync("EXEC dbo.SP_BankAccounts_List @IncludeInactive = 1"));
        Oracle.SameJson(reply.Body, expected).ShouldBeTrue($"Served: {reply.Body}\nExpected: {expected.ToJsonString()}");
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    public async Task Only_an_administrator_can_use_it(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("Prueba"), key: NewKey());
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), Body("Prueba"), NewKey());

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_token_of_an_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        await database.ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE Email = N'admin@cuentas.test'");

        var reply = await CreateAsync(Body("Prueba sin permiso"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await database.QueryAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE BankName = N'Prueba sin permiso'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_the_account_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("  Prueba banco  ", "  100-1  "));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_BankAccounts_Save @IDActor = @user, @BankName = N'Prueba banco', @AccountType = N'Checking', @AccountNumber = N'100-2', @HolderName = N'Pastelería', @IsActive = 1, @IDSaved = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idBankAccount"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["BankName"].ShouldBe("Prueba banco");
        row["AccountNumber"].ShouldBe("100-1");
        row["Currency"].ShouldBe("GTQ");
        row["IsActive"].ShouldBe(true);

        var mine = (await AuditAsync(id))[0];
        var theirs = (await AuditAsync((int)byProcedure[0]["Id"]!))[0];
        mine["Action"].ShouldBe(theirs["Action"]);
        mine["IDUser"].ShouldBe(_administrator);
        Oracle.SameJson(JsonNode.Parse((string)mine["NewValue"]!), JsonNode.Parse((string)theirs["NewValue"]!)).ShouldBeTrue($"{mine["NewValue"]} / {theirs["NewValue"]}");
    }

    [Theory]
    [InlineData("""{"accountType":"Checking","accountNumber":"1","holderName":"x"}""", "bankName")]
    [InlineData("""{"bankName":"Prueba","accountType":"Current","accountNumber":"1","holderName":"x"}""", "accountType")]
    [InlineData("""{"bankName":"Prueba","accountType":"Checking","accountNumber":"   ","holderName":"x"}""", "accountNumber")]
    [InlineData("""{"bankName":"Prueba","accountType":"Checking","accountNumber":"1"}""", "holderName")]
    [InlineData("""{"bankName":"Prueba","accountType":"Checking","accountNumber":"1","holderName":"x","isActive":null}""", "isActive")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
        OpenApiContract.Load().Check("POST", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_number_in_the_same_bank_cannot_be_registered_twice()
    {
        await CreatedIdAsync("Prueba repetida", "200-1");
        var other = await CreatedIdAsync("Prueba repetida", "200-2");

        var created = await CreateAsync(Body("Prueba repetida", "200-1"));
        var edited = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{other}", Token, Body("Prueba repetida", "200-1"));

        created.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(created).ShouldBe("CONFLICT");
        edited.Status.ShouldBe(HttpStatusCode.Conflict);
        OpenApiContract.Load().Check("POST", Path, 409, created.Body).ShouldBeEmpty();
        (await AuditAsync(other)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Edits_the_account_and_records_it()
    {
        var id = await CreatedIdAsync("Prueba editable");

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Prueba editada", "300-1", "Savings", "   "));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, reply.Body).ShouldBeEmpty();
        var row = await RowAsync(id);
        row["BankName"].ShouldBe("Prueba editada");
        row["AccountType"].ShouldBe("Savings");
        row["Instructions"].ShouldBeNull();
        var last = (await AuditAsync(id))[^1];
        last["Action"].ShouldBe("Update");
        ((string)last["NewValue"]!).ShouldNotContain("300-1");
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("abc", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Cannot_edit_what_does_not_exist(string id, HttpStatusCode status, string code)
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Prueba"));

        reply.Status.ShouldBe(status);
        Code(reply).ShouldBe(code);
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.BankAccounts")]
    [InlineData("UPDATE dbo.BankAccounts SET IsActive = IsActive")]
    public async Task The_application_account_can_write_what_these_changes_need(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("DELETE FROM dbo.BankAccounts")]
    [InlineData("UPDATE dbo.BankAccounts SET Currency = Currency")]
    public async Task The_application_account_cannot_write_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
