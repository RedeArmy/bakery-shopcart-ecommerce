// Nombres de bancos y de personas en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using ShopCart.Payments.Domain;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>/api/v1/admin/bank-accounts</c>: responde y deja la base como los procedimientos <c>SP_BankAccounts_*</c> que reemplaza
/// (bitácora incluida), con los códigos de error y la idempotencia de Express.
/// </summary>
[Trait("Category", "Database")]
public sealed class BankAccountAdministrationTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/bank-accounts";

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            DELETE FROM dbo.BankAccounts WHERE AccountNumber LIKE N'PRB-%';
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@cuentas.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@cuentas.test', N'x', N'Admin de cuentas');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@cuentas.test';
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@cuentas.test'"))[0]["IDUser"]!;
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Body(string bank, string number = "PRB-001-1", string type = "Checking", string? instructions = "Enviar la boleta") =>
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

    private async Task<int> CreatedIdAsync(string bank, string number = "PRB-001-1")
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
        var id = await CreatedIdAsync("Banco Azteca");
        await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token,
            """{"bankName":"Banco Azteca","accountType":"Savings","accountNumber":"PRB-001-1","holderName":"Otra","isActive":false}""");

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
        await database.ExecuteAsync("UPDATE dbo.Users SET IDRole = 1 WHERE Email = N'admin@cuentas.test'");

        var reply = await CreateAsync(Body("Banco Nexa"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await database.QueryAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE AccountNumber = N'PRB-001-1'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_the_account_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("  Banco Industrial  ", "  PRB-100-1  "));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_BankAccounts_Save @IDActor = @user, @BankName = N'Banco Industrial', @AccountType = N'Checking', @AccountNumber = N'PRB-100-2', @HolderName = N'Pastelería', @IsActive = 1, @IDSaved = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idBankAccount"]!.GetValue<int>();
        var row = await RowAsync(id);
        row["BankName"].ShouldBe("Banco Industrial");
        row["AccountNumber"].ShouldBe("PRB-100-1");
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
        await CreatedIdAsync("Banco Promerica", "PRB-200-1");
        var other = await CreatedIdAsync("Banco Promerica", "PRB-200-2");

        var created = await CreateAsync(Body("Banco Promerica", "PRB-200-1"));
        var edited = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{other}", Token, Body("Banco Promerica", "PRB-200-1"));

        created.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(created).ShouldBe("CONFLICT");
        edited.Status.ShouldBe(HttpStatusCode.Conflict);
        OpenApiContract.Load().Check("POST", Path, 409, created.Body).ShouldBeEmpty();
        (await AuditAsync(other)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_bank_outside_the_list_is_refused_but_an_old_account_keeps_its_name()
    {
        var created = await CreateAsync(Body("Banco Inventado", "PRB-400-1"));
        var id = await CreatedIdAsync("Banco Industrial", "PRB-400-2");
        var renamed = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Banco Inventado", "PRB-400-2"));
        await database.ExecuteAsync($"UPDATE dbo.BankAccounts SET BankName = N'Banco Antiguo' WHERE IDBankAccount = {id}");
        var kept = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Banco Antiguo", "PRB-400-2"));

        created.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(created).ShouldBe("UNKNOWN_BANK");
        Code(renamed).ShouldBe("UNKNOWN_BANK");
        OpenApiContract.Load().Check("POST", Path, 422, created.Body).ShouldBeEmpty();
        kept.Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_repeat_of_a_removed_account_asks_to_reactivate_it()
    {
        var id = await CreatedIdAsync("Banco Industrial", "PRB-500-1");
        await database.ExecuteAsync($"UPDATE dbo.BankAccounts SET IsActive = 0 WHERE IDBankAccount = {id}");

        var reply = await CreateAsync(Body("Banco Industrial", "PRB-500-1"));

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(reply).ShouldBe("BANK_ACCOUNT_REMOVED");
    }

    // La lista está en dos sitios: la pantalla la ofrece y el servidor la exige
    [Fact]
    public void The_screen_offers_the_same_banks_the_server_accepts()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(System.IO.Path.Combine(folder.FullName, "frontend", "package.json")))
        {
            folder = folder.Parent;
        }

        var source = File.ReadAllText(System.IO.Path.Combine(folder.ShouldNotBeNull().FullName, "frontend", "src", "features", "bank-accounts", "model", "banks.ts"));
        var offered = source.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith('\'') && line.EndsWith("',", StringComparison.Ordinal)).Select(line => line[1..^2]);

        offered.ShouldBe(BankAccountRules.Banks, ignoreOrder: true);
    }

    [Fact]
    public async Task Edits_the_account_and_records_it()
    {
        var id = await CreatedIdAsync("Banco INV");

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Vivibanco", "PRB-300-1", "Savings", "   "));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, reply.Body).ShouldBeEmpty();
        var row = await RowAsync(id);
        row["BankName"].ShouldBe("Vivibanco");
        row["AccountType"].ShouldBe("Savings");
        row["Instructions"].ShouldBeNull();
        var last = (await AuditAsync(id))[^1];
        last["Action"].ShouldBe("Update");
        ((string)last["NewValue"]!).ShouldNotContain("PRB-300-1");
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
