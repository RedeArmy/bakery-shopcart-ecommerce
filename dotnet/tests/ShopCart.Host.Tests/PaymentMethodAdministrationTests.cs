// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>/api/v1/admin/payment-methods</c>: las primeras escrituras del backend .NET. Responden y dejan la base como los procedimientos
/// <c>SP_PaymentMethods_*</c> que reemplazan (bitácora incluida), con los códigos de error y la idempotencia de Express.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class PaymentMethodAdministrationTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/payment-methods";

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        // Los métodos 1 y 2 son de la semilla; lo que creen estas pruebas empieza por «Prueba»
        await database.ExecuteAsync("""
            DELETE FROM dbo.PaymentMethods WHERE Title LIKE N'Prueba%';
            DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-%';
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@pagos.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@pagos.test', N'x', N'Admin de pagos');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@pagos.test';
            """);
        var rows = await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@pagos.test'");
        _administrator = (int)rows[0]["IDUser"]!;
        // La bitácora no se puede borrar (disparador) y los identificadores se reutilizan: cada prueba mira solo lo que ella escribió
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Body(string title, string kind = "Deposit", bool delivery = true, bool pickup = true, string? description = "Detalle") =>
        new JsonObject
        {
            ["kind"] = kind,
            ["title"] = title,
            ["description"] = description,
            ["appliesToDelivery"] = delivery,
            ["appliesToPickup"] = pickup,
        }.ToJsonString();

    private static string NewKey() => $"prueba-{Guid.NewGuid():N}";

    private Task<ApiWriteResponse> CreateAsync(string body, string? key = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body, key ?? NewKey());

    private async Task<int> CreatedIdAsync(string title, string kind = "Deposit")
    {
        var reply = await CreateAsync(Body(title, kind));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idPaymentMethod"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.PaymentMethods WHERE IDPaymentMethod = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'PaymentMethods' AND EntityName = N'PaymentMethod' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    private async Task<int> CountAsync() =>
        (int)(await database.QueryAsync("SELECT COUNT(*) AS Total FROM dbo.PaymentMethods"))[0]["Total"]!;

    [Fact]
    public async Task Lists_what_the_stored_procedure_lists_including_the_deactivated_ones()
    {
        var id = await CreatedIdAsync("Prueba desactivada");
        await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        var reply = await ApiClient.GetAsync(database, Path, Token);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var expected = Oracle.Rows(await database.QueryAsync("EXEC dbo.SP_PaymentMethods_List @IncludeInactive = 1"));
        Oracle.SameJson(reply.Body, expected).ShouldBeTrue($"Served: {reply.Body}\nExpected: {expected.ToJsonString()}");
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/2")]
    [InlineData("DELETE", "/2")]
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
        await database.ExecuteAsync("UPDATE dbo.Users SET IDRole = 1 WHERE Email = N'admin@pagos.test'");
        var before = await CountAsync();

        var reply = await CreateAsync(Body("Prueba sin permiso"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await CountAsync()).ShouldBe(before);
    }

    [Fact]
    public async Task Creates_the_method_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("  Prueba efectivo  ", "Cash", delivery: true, pickup: false, description: "   "));
        var byProcedure = await database.QueryAsync(
            "DECLARE @id TINYINT; EXEC dbo.SP_PaymentMethods_Create @Kind = N'Cash', @Title = N'Prueba efectivo del procedimiento', @Description = N'   ', @AppliesToDelivery = 1, @AppliesToPickup = 0, @IDActor = @user, @IDPaymentMethod = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idPaymentMethod"]!.GetValue<int>();
        var reference = Convert.ToInt32(byProcedure[0]["Id"], System.Globalization.CultureInfo.InvariantCulture);

        var row = await RowAsync(id);
        row["Code"].ShouldBe($"CASH_{id}");
        row["Title"].ShouldBe("Prueba efectivo");
        row["Name"].ShouldBe("Prueba efectivo");
        row["Description"].ShouldBeNull();
        // El efectivo es solo para recogidas, se pida lo que se pida
        row["AppliesToDelivery"].ShouldBe(false);
        row["AppliesToPickup"].ShouldBe(true);

        var mine = (await AuditAsync(id))[0];
        var theirs = (await AuditAsync(reference))[0];
        mine["Action"].ShouldBe(theirs["Action"]);
        mine["IDUser"].ShouldBe(_administrator);
        var expected = JsonNode.Parse((string)theirs["NewValue"]!)!.AsObject();
        expected["IDPaymentMethod"] = id;
        expected["Code"] = $"CASH_{id}";
        expected["Title"] = "Prueba efectivo";
        Oracle.SameJson(JsonNode.Parse((string)mine["NewValue"]!), expected).ShouldBeTrue($"{mine["NewValue"]} / {theirs["NewValue"]}");
    }

    [Theory]
    [InlineData("""{"title":"Prueba","appliesToDelivery":true,"appliesToPickup":true}""", "kind")]
    [InlineData("""{"kind":"Card","title":"Prueba","appliesToDelivery":true,"appliesToPickup":true}""", "kind")]
    [InlineData("""{"kind":"Deposit","title":"   ","appliesToDelivery":true,"appliesToPickup":true}""", "title")]
    [InlineData("""{"kind":"Deposit","title":"Prueba","appliesToDelivery":"true","appliesToPickup":true}""", "appliesToDelivery")]
    [InlineData("""{"kind":"Deposit","title":"Prueba","description":5,"appliesToDelivery":true,"appliesToPickup":true}""", "description")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
        OpenApiContract.Load().Check("POST", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Rejects_a_method_that_applies_to_nothing_and_a_broken_body()
    {
        var nothing = await CreateAsync(Body("Prueba nada", delivery: false, pickup: false));
        var broken = await CreateAsync("{\"kind\":");

        nothing.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(nothing).ShouldBe("INVALID_PARAMETER");
        broken.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(broken).ShouldBe("INVALID_JSON");
    }

    [Fact]
    public async Task An_active_title_cannot_be_repeated_but_a_deactivated_one_can()
    {
        var id = await CreatedIdAsync("Prueba banco");

        var duplicate = await CreateAsync(Body("PRUEBA BANCO"));
        await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);
        var afterDeactivation = await CreateAsync(Body("Prueba banco"));

        duplicate.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(duplicate).ShouldBe("PAYMENT_METHOD_TITLE_IN_USE");
        OpenApiContract.Load().Check("POST", Path, 409, duplicate.Body).ShouldBeEmpty();
        afterDeactivation.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Edits_and_reactivates_keeping_what_was_there_in_the_audit_log()
    {
        var id = await CreatedIdAsync("Prueba original");
        await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token,
            """{"title":"Prueba editada","appliesToDelivery":false,"appliesToPickup":true,"isActive":true,"code":"se ignora"}""");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, reply.Body).ShouldBeEmpty();
        var row = await RowAsync(id);
        row["Title"].ShouldBe("Prueba editada");
        row["Description"].ShouldBeNull();
        row["IsActive"].ShouldBe(true);
        row["UpdatedAt"].ShouldNotBeNull();
        row["Code"].ShouldBe($"DEPOSIT_{id}");
        var last = (await AuditAsync(id))[^1];
        last["Action"].ShouldBe("Update");
        JsonNode.Parse((string)last["PreviousValue"]!)!["Title"]!.GetValue<string>().ShouldBe("Prueba original");
        JsonNode.Parse((string)last["PreviousValue"]!)!["IsActive"]!.GetValue<bool>().ShouldBeFalse();
        JsonNode.Parse((string)last["NewValue"]!)!["Title"]!.GetValue<string>().ShouldBe("Prueba editada");
    }

    [Theory]
    [InlineData("250", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("99999", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("0", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    [InlineData("abc", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Cannot_change_what_does_not_exist(string id, HttpStatusCode status, string code)
    {
        var edit = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, Body("Prueba otra"));
        var removal = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        edit.Status.ShouldBe(status);
        removal.Status.ShouldBe(status);
        Code(edit).ShouldBe(code);
        Code(removal).ShouldBe(code);
    }

    // ADR-0042: el administrador pausa la tarjeta y la vuelve a ofrecer sin desplegar nada
    [Fact]
    public async Task The_card_is_paused_and_resumed_from_the_panel()
    {
        const string State = "SELECT CAST(IsActive AS INT) AS Value FROM dbo.PaymentMethods WHERE IDPaymentMethod = 1";
        var before = await RowAsync(1);
        try
        {
            var paused = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/1", Token);
            var whilePaused = (await database.QueryAsync(State))[0]["Value"];
            var resumed = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/1", Token,
                """{"title":"Prueba tarjeta","appliesToDelivery":true,"appliesToPickup":true,"isActive":true}""");

            paused.Status.ShouldBe(HttpStatusCode.OK);
            whilePaused.ShouldBe(0);
            resumed.Status.ShouldBe(HttpStatusCode.OK);
            var row = await RowAsync(1);
            row["IsActive"].ShouldBe(true);
            row["Kind"].ShouldBe("Card");
        }
        finally
        {
            await database.ExecuteAsync($"""
                UPDATE dbo.PaymentMethods SET Title = N'{before["Title"]}', Name = N'{before["Name"]}', IsActive = 1,
                  AppliesToDelivery = {((bool)before["AppliesToDelivery"]! ? 1 : 0)}, AppliesToPickup = {((bool)before["AppliesToPickup"]! ? 1 : 0)}
                WHERE IDPaymentMethod = 1
                """);
        }
    }

    [Fact]
    public async Task Deactivating_twice_changes_and_records_it_once()
    {
        var id = await CreatedIdAsync("Prueba una vez");

        var first = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);
        var second = await ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Status.ShouldBe(HttpStatusCode.OK);
        second.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        OpenApiContract.Load().Check("DELETE", $"{Path}/{id}", 200, second.Body).ShouldBeEmpty();
        (await AuditAsync(id)).Count(entry => (string)entry["Action"]! == "Deactivate").ShouldBe(1);
    }

    [Fact]
    public async Task A_creation_needs_a_well_formed_idempotency_key()
    {
        var missing = await ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, Body("Prueba sin llave"));
        var malformed = await CreateAsync(Body("Prueba llave mala"), "corta");

        missing.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(missing).ShouldBe("IDEMPOTENCY_KEY_REQUIRED");
        malformed.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(malformed).ShouldBe("IDEMPOTENCY_KEY_INVALID");
    }

    [Fact]
    public async Task Repeating_a_request_returns_the_first_answer_without_doing_it_again()
    {
        var key = NewKey();
        var first = await CreateAsync(Body("Prueba repetida"), key);
        var total = await CountAsync();

        var again = await CreateAsync(Body("Prueba repetida"), key);
        var different = await CreateAsync(Body("Prueba distinta"), key);

        first.Replayed.ShouldBeFalse();
        again.Status.ShouldBe(HttpStatusCode.Created);
        again.Replayed.ShouldBeTrue();
        Oracle.SameJson(again.Body, first.Body).ShouldBeTrue($"{again.Body} / {first.Body}");
        different.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(different).ShouldBe("IDEMPOTENCY_KEY_REUSED");
        (await CountAsync()).ShouldBe(total);
    }

    [Fact]
    public async Task A_request_still_in_progress_asks_to_wait_and_an_abandoned_one_is_taken_over()
    {
        var key = NewKey();
        var body = Body("Prueba en proceso");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"POST\n{Path}\n{body}")));
        await CreateAsync(body, key);
        await database.ExecuteAsync($"""
            DELETE FROM dbo.PaymentMethods WHERE Title = N'Prueba en proceso';
            UPDATE dbo.IdempotentRequests SET Status = N'InProgress', HttpStatus = NULL, ResponseBody = NULL, RequestHash = '{hash}', ProcessingStartedAt = SYSUTCDATETIME() WHERE IdempotencyKey = N'{key}';
            """);

        var waiting = await CreateAsync(body, key);
        await database.ExecuteAsync($"UPDATE dbo.IdempotentRequests SET ProcessingStartedAt = DATEADD(minute, -2, SYSUTCDATETIME()) WHERE IdempotencyKey = N'{key}';");
        var takenOver = await CreateAsync(body, key);

        waiting.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(waiting).ShouldBe("REQUEST_IN_PROGRESS");
        waiting.RetryAfter.ShouldNotBeNull();
        takenOver.Status.ShouldBe(HttpStatusCode.Created);
        takenOver.Replayed.ShouldBeFalse();
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.PaymentMethods")]
    [InlineData("UPDATE dbo.PaymentMethods SET IsActive = IsActive")]
    [InlineData("INSERT INTO dbo.AuditLog (Module, EntityName, EntityKey, Action) VALUES (N'PaymentMethods', N'PaymentMethod', N'0', N'Create')")]
    [InlineData("UPDATE dbo.IdempotentRequests SET Status = Status")]
    public async Task The_application_account_can_write_what_these_changes_need(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("DELETE FROM dbo.PaymentMethods")]
    [InlineData("UPDATE dbo.AuditLog SET Module = N'x'")]
    [InlineData("DELETE FROM dbo.AuditLog")]
    [InlineData("DELETE FROM dbo.IdempotentRequests")]
    [InlineData("UPDATE dbo.Users SET IDRole = 3")]
    [InlineData("UPDATE dbo.Configuration SET SettingValue = N'1'")]
    [InlineData("UPDATE dbo.Orders SET IDBranch = NULL")]
    public async Task The_application_account_cannot_write_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
