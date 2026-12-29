// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El listado, el alta, la edición, la baja, la reactivación y el borrado de cupones. Responden y dejan la base como los
/// procedimientos <c>SP_Coupons_*</c> que reemplazan (bitácora incluida), con sus códigos de error.
/// </summary>
[Trait("Category", "Database")]
public sealed class CouponAdministrationTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/coupons";

    // Los cupones de estas pruebas empiezan por PRUEBACUP; un pedido que cite uno se llama CUP-n
    private const string Cleanup = """
        DECLARE @coupons TABLE (IDCoupon INT PRIMARY KEY);
        INSERT @coupons SELECT IDCoupon FROM dbo.Coupons WHERE Code LIKE N'PRUEBACUP%';
        DELETE FROM dbo.CouponUsages WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Orders WHERE OrderNumber LIKE N'CUP-%';
        UPDATE dbo.Carts SET IDCoupon = NULL WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@cupones.test');
        DELETE FROM dbo.Coupons WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba cup%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba cup%';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-cup-%';
        """;

    private int _administrator;
    private int _customer;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@cupones.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@cupones.test', N'x', N'Admin de cupones');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@cupones.test';
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'cliente@cupones.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente@cupones.test', N'x', N'Cliente de cupones');
            """);
        _administrator = await ScalarAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'admin@cupones.test'");
        _customer = await ScalarAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@cupones.test'");
        // La bitácora no se puede borrar: cada prueba mira solo lo que ella escribió
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private async Task<int> ScalarAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private static JsonObject Body(string? code = null, string type = "FixedAmount", string value = "10.00", string startsAt = "2030-01-01T00:00:00Z", string endsAt = "2030-12-31T00:00:00Z")
    {
        var body = new JsonObject { ["type"] = type, ["value"] = value, ["startsAt"] = startsAt, ["endsAt"] = endsAt };
        if (code is not null)
        {
            body["code"] = code;
        }

        return body;
    }

    private Task<ApiWriteResponse> CreateAsync(JsonObject body, string? key = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, body.ToJsonString(), key ?? $"prueba-cup-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> UpdateAsync(int id, JsonObject body) =>
        ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token, body.ToJsonString());

    private Task<ApiWriteResponse> DeactivateAsync(int id) => ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}", Token);

    private Task<ApiWriteResponse> ReactivateAsync(int id) =>
        ApiClient.SendAsync(database, HttpMethod.Post, $"{Path}/{id}/reactivate", Token, key: $"prueba-cup-{Guid.NewGuid():N}");

    private Task<ApiWriteResponse> DeleteAsync(int id) => ApiClient.SendAsync(database, HttpMethod.Delete, $"{Path}/{id}/permanent", Token);

    private async Task<int> CreatedIdAsync(string code, JsonObject? body = null)
    {
        var reply = await CreateAsync(body ?? Body(code));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idCoupon"]!.GetValue<int>();
    }

    // El cupón tal como lo deja el procedimiento: es el oráculo con el que se compara lo que escribe .NET
    private async Task<int> ByProcedureAsync(string code, string type = "FixedAmount", string value = "10.00") =>
        (int)(await database.QueryAsync(
            "DECLARE @id INT; EXEC dbo.SP_Coupons_Create @IDActor = @user, @Code = @code, @Type = @type, @Value = @value, @StartsAt = '2030-01-01', @EndsAt = '2030-12-31', @IDCoupon = @id OUTPUT; SELECT @id AS Id;",
            ("@user", _administrator), ("@code", code), ("@type", type), ("@value", decimal.Parse(value, CultureInfo.InvariantCulture))))[0]["Id"]!;

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string Message(ApiWriteResponse reply) => reply.Body!["error"]!["message"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Coupons WHERE IDCoupon = @id", ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Coupons' AND EntityName = N'Coupon' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    // Dos entradas de la bitácora son la misma salvo el identificador y el código, que son de cada cupón
    private static bool SameEntry(string? mine, string? theirs, int myId, string myCode)
    {
        if (mine is null || theirs is null)
        {
            return mine is null && theirs is null;
        }

        var expected = JsonNode.Parse(theirs)!.AsObject();
        if (expected.ContainsKey("IDCoupon"))
        {
            expected["IDCoupon"] = myId;
            expected["Code"] = myCode;
        }

        return Oracle.SameJson(JsonNode.Parse(mine), expected);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    [InlineData("DELETE", "/1")]
    [InlineData("POST", "/1/reactivate")]
    [InlineData("DELETE", "/1/permanent")]
    public async Task Only_an_administrator_can_use_it(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("PRUEBACUP").ToJsonString());
        var operatorReply = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign("Operator"), Body("PRUEBACUP").ToJsonString());

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        await database.ExecuteAsync("UPDATE dbo.Users SET IDRole = 1 WHERE Email = N'admin@cupones.test'");

        var reply = await CreateAsync(Body("PRUEBACUPSINPERMISO"));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPSINPERMISO'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task Creates_a_coupon_and_records_it_like_the_stored_procedure_does()
    {
        var reply = await CreateAsync(Body("PRUEBACUPNUEVO"));
        var theirs = await ByProcedureAsync("PRUEBACUPPROC");

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var id = reply.Body!["idCoupon"]!.GetValue<int>();
        var mine = await RowAsync(id);
        var other = await RowAsync(theirs);
        foreach (var column in new[] { "Type", "Value", "MinimumAmount", "StartsAt", "EndsAt", "TotalUsageLimit", "PerCustomerUsageLimit", "UsageCount", "IDCategory", "IsActive" })
        {
            mine[column].ShouldBe(other[column], column);
        }

        var myEntry = (await AuditAsync(id)).ShouldHaveSingleItem();
        var theirEntry = (await AuditAsync(theirs)).ShouldHaveSingleItem();
        myEntry["Action"].ShouldBe(theirEntry["Action"]);
        myEntry["IDUser"].ShouldBe(_administrator);
        SameEntry((string?)myEntry["NewValue"], (string?)theirEntry["NewValue"], id, "PRUEBACUPNUEVO")
            .ShouldBeTrue($"{myEntry["NewValue"]} / {theirEntry["NewValue"]}");
        myEntry["PreviousValue"].ShouldBeNull();
    }

    [Fact]
    public async Task Writes_the_code_in_capitals_and_the_minimum_amount_defaults_to_zero()
    {
        var id = await CreatedIdAsync("x", Body("  pruebacupminus  "));

        var row = await RowAsync(id);

        row["Code"].ShouldBe("PRUEBACUPMINUS");
        row["MinimumAmount"].ShouldBe(0.00m);
    }

    [Fact]
    public async Task Refuses_a_code_that_is_taken_whatever_its_case()
    {
        await CreatedIdAsync("PRUEBACUPREPETIDO");

        var again = await CreateAsync(Body("pruebacuprepetido"));

        again.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(again).ShouldBe("CONFLICT");
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPREPETIDO'")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Of_simultaneous_creations_with_one_code_only_one_wins()
    {
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateAsync(Body("PRUEBACUPCARRERA"))));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Count(reply => reply.Status == HttpStatusCode.Conflict).ShouldBe(7);
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPCARRERA'")).Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("code", "\"ab\"")]
    [InlineData("code", "\"CON ESPACIO\"")]
    [InlineData("code", "\"ÑANDÚ\"")]
    [InlineData("code", "7")]
    [InlineData("code", null)]
    [InlineData("type", "\"Other\"")]
    [InlineData("type", "\"percentage\"")]
    [InlineData("type", null)]
    [InlineData("value", "\"10\"")]
    [InlineData("value", "10.5")]
    [InlineData("value", "\"1.234\"")]
    [InlineData("value", null)]
    [InlineData("minimumAmount", "null")]
    [InlineData("minimumAmount", "\"-1.00\"")]
    [InlineData("startsAt", "\"2030-01-01\"")]
    [InlineData("startsAt", "\"2030-01-01T00:00:00\"")]
    [InlineData("endsAt", "5")]
    [InlineData("endsAt", null)]
    [InlineData("totalUsageLimit", "0")]
    [InlineData("totalUsageLimit", "\"3\"")]
    [InlineData("totalUsageLimit", "1.5")]
    [InlineData("perCustomerUsageLimit", "-2")]
    [InlineData("categoryId", "0")]
    [InlineData("categoryId", "\"abc\"")]
    public async Task Refuses_a_body_that_does_not_fit_the_contract(string field, string? raw)
    {
        var body = Body("PRUEBACUPCUERPO");
        if (raw is null)
        {
            body.Remove(field);
        }
        else
        {
            body[field] = JsonNode.Parse(raw);
        }

        var reply = await CreateAsync(body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPCUERPO'")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("FixedAmount", "0.00", "2030-01-01T00:00:00Z", "2030-12-31T00:00:00Z")]
    [InlineData("Percentage", "100.01", "2030-01-01T00:00:00Z", "2030-12-31T00:00:00Z")]
    [InlineData("FixedAmount", "5.00", "2030-06-01T00:00:00Z", "2030-06-01T00:00:00Z")]
    [InlineData("FixedAmount", "5.00", "2030-06-02T00:00:00Z", "2030-06-01T00:00:00Z")]
    public async Task Refuses_the_values_that_only_the_rules_can_tell_apart(string type, string value, string startsAt, string endsAt)
    {
        var reply = await CreateAsync(Body("PRUEBACUPREGLA", type, value, startsAt, endsAt));

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_PARAMETER");
        Message(reply).ShouldStartWith("A Type (Percentage or FixedAmount)");
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPREGLA'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_hundred_percent_is_valid_and_a_category_must_exist_and_be_active()
    {
        await database.ExecuteAsync("""
            INSERT INTO dbo.Categories (Name, IsActive) VALUES (N'Prueba cup activa', 1), (N'Prueba cup inactiva', 0);
            """);
        var active = await ScalarAsync("SELECT IDCategory AS Id FROM dbo.Categories WHERE Name = N'Prueba cup activa'");
        var inactive = await ScalarAsync("SELECT IDCategory AS Id FROM dbo.Categories WHERE Name = N'Prueba cup inactiva'");

        var full = await CreateAsync(Body("PRUEBACUPCIEN", "Percentage", "100.00"));
        var scoped = Body("PRUEBACUPCAT");
        scoped["categoryId"] = active;
        var inCategory = await CreateAsync(scoped);
        foreach (var category in new[] { inactive, 999999 })
        {
            var refused = Body("PRUEBACUPSINCAT");
            refused["categoryId"] = category;
            var reply = await CreateAsync(refused);
            reply.Status.ShouldBe(HttpStatusCode.NotFound);
            Message(reply).ShouldBe("Category not found.");
        }

        full.Status.ShouldBe(HttpStatusCode.Created);
        inCategory.Status.ShouldBe(HttpStatusCode.Created);
        (await RowAsync(inCategory.Body!["idCoupon"]!.GetValue<int>()))["IDCategory"].ShouldBe(active);
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPSINCAT'")).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_write_needs_its_key_and_repeating_it_does_not_create_two()
    {
        var without = await ApiClient.SendAsync(database, HttpMethod.Post, Path, Token, Body("PRUEBACUPLLAVE").ToJsonString());
        var key = $"prueba-cup-{Guid.NewGuid():N}";

        var first = await CreateAsync(Body("PRUEBACUPLLAVE"), key);
        var again = await CreateAsync(Body("PRUEBACUPLLAVE"), key);

        without.Status.ShouldBe(HttpStatusCode.BadRequest);
        again.Replayed.ShouldBeTrue();
        again.Body!.ToJsonString().ShouldBe(first.Body!.ToJsonString());
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE Code = N'PRUEBACUPLLAVE'")).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Edits_the_conditions_and_records_the_change_like_the_stored_procedure_does()
    {
        var id = await CreatedIdAsync("PRUEBACUPEDITA");
        var theirs = await ByProcedureAsync("PRUEBACUPEDITAPROC");
        var changes = Body("IGNORADO", "Percentage", "15.50", "2031-02-01T06:00:00Z", "2031-03-01T18:30:15.250Z");
        changes["minimumAmount"] = "40.00";
        changes["totalUsageLimit"] = 50;
        changes["perCustomerUsageLimit"] = 2;

        var reply = await UpdateAsync(id, changes);
        await database.QueryAsync(
            "EXEC dbo.SP_Coupons_Update @IDActor = @user, @IDCoupon = @id, @Type = N'Percentage', @Value = 15.50, @MinimumAmount = 40.00, @StartsAt = '2031-02-01T06:00:00', @EndsAt = '2031-03-01T18:30:15.250', @TotalUsageLimit = 50, @PerCustomerUsageLimit = 2",
            ("@user", _administrator), ("@id", theirs));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, reply.Body).ShouldBeEmpty();
        reply.Body!["idCoupon"]!.GetValue<int>().ShouldBe(id);
        var mine = await RowAsync(id);
        var other = await RowAsync(theirs);
        mine["Code"].ShouldBe("PRUEBACUPEDITA");
        foreach (var column in new[] { "Type", "Value", "MinimumAmount", "StartsAt", "EndsAt", "TotalUsageLimit", "PerCustomerUsageLimit", "IDCategory", "IsActive" })
        {
            mine[column].ShouldBe(other[column], column);
        }

        var myEntry = (await AuditAsync(id))[^1];
        var theirEntry = (await AuditAsync(theirs))[^1];
        myEntry["Action"].ShouldBe("Update");
        SameEntry((string?)myEntry["PreviousValue"], (string?)theirEntry["PreviousValue"], id, "PRUEBACUPEDITA").ShouldBeTrue($"{myEntry["PreviousValue"]} / {theirEntry["PreviousValue"]}");
        SameEntry((string?)myEntry["NewValue"], (string?)theirEntry["NewValue"], id, "PRUEBACUPEDITA").ShouldBeTrue($"{myEntry["NewValue"]} / {theirEntry["NewValue"]}");
    }

    [Fact]
    public async Task Saving_the_same_conditions_leaves_no_entry()
    {
        var id = await CreatedIdAsync("PRUEBACUPIGUAL");

        var reply = await UpdateAsync(id, Body());

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditAsync(id)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_edit_cannot_set_the_limit_below_the_uses_already_consumed()
    {
        var id = await CreatedIdAsync("PRUEBACUPUSOS");
        await database.ExecuteAsync("UPDATE dbo.Coupons SET TotalUsageLimit = 5, UsageCount = 3 WHERE Code = N'PRUEBACUPUSOS'");
        var below = Body();
        below["totalUsageLimit"] = 2;
        var equal = Body();
        equal["totalUsageLimit"] = 3;

        var refused = await UpdateAsync(id, below);
        var accepted = await UpdateAsync(id, equal);

        refused.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(refused).ShouldBe("BUSINESS_RULE_VIOLATION");
        Message(refused).ShouldBe("The total usage limit cannot be below the uses already consumed.");
        accepted.Status.ShouldBe(HttpStatusCode.OK);
        (await RowAsync(id))["TotalUsageLimit"].ShouldBe(3);
    }

    [Fact]
    public async Task An_edit_of_what_does_not_exist_is_not_found()
    {
        var missing = await UpdateAsync(999999, Body());
        var withoutCategory = Body();
        withoutCategory["categoryId"] = 999999;
        var id = await CreatedIdAsync("PRUEBACUPSINCATEDIT");
        var category = await UpdateAsync(id, withoutCategory);
        var invalid = await UpdateAsync(id, Body(value: "0.00"));
        var broken = await UpdateAsync(id, Body(type: "Other"));
        var badId = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/abc", Token, Body().ToJsonString());

        missing.Status.ShouldBe(HttpStatusCode.NotFound);
        Message(missing).ShouldBe("Coupon not found.");
        category.Status.ShouldBe(HttpStatusCode.NotFound);
        Message(category).ShouldBe("Category not found.");
        invalid.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(invalid).ShouldBe("INVALID_PARAMETER");
        broken.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(broken).ShouldBe("VALIDATION_ERROR");
        badId.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deactivating_and_reactivating_are_idempotent_and_record_once_like_the_procedures_do()
    {
        var id = await CreatedIdAsync("PRUEBACUPESTADO");
        var theirs = await ByProcedureAsync("PRUEBACUPESTADOPROC");

        var off = await DeactivateAsync(id);
        var offAgain = await DeactivateAsync(id);
        var on = await ReactivateAsync(id);
        var onAgain = await ReactivateAsync(id);
        await database.QueryAsync(
            "EXEC dbo.SP_Coupons_Deactivate @IDActor = @user, @IDCoupon = @id; EXEC dbo.SP_Coupons_Deactivate @IDActor = @user, @IDCoupon = @id; EXEC dbo.SP_Coupons_Reactivate @IDActor = @user, @IDCoupon = @id; EXEC dbo.SP_Coupons_Reactivate @IDActor = @user, @IDCoupon = @id",
            ("@user", _administrator), ("@id", theirs));

        off.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        offAgain.Status.ShouldBe(HttpStatusCode.OK);
        on.Body!["isActive"]!.GetValue<bool>().ShouldBeTrue();
        onAgain.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("DELETE", $"{Path}/{id}", 200, off.Body).ShouldBeEmpty();
        OpenApiContract.Load().Check("POST", $"{Path}/{id}/reactivate", 200, on.Body).ShouldBeEmpty();
        var mine = (await AuditAsync(id)).Skip(1).ToList();
        var other = (await AuditAsync(theirs)).Skip(1).ToList();
        mine.Count.ShouldBe(2);
        mine.Select(entry => (entry["Action"], entry["PreviousValue"], entry["NewValue"]))
            .ShouldBe(other.Select(entry => (entry["Action"], entry["PreviousValue"], entry["NewValue"])));
    }

    [Fact]
    public async Task Reactivating_does_not_touch_the_dates_and_a_missing_coupon_is_not_found()
    {
        var id = await CreatedIdAsync("PRUEBACUPVENCIDO", Body("PRUEBACUPVENCIDO", startsAt: "2020-01-01T00:00:00Z", endsAt: "2020-12-31T00:00:00Z"));
        await DeactivateAsync(id);

        var reply = await ReactivateAsync(id);
        var missing = await ReactivateAsync(999999);
        var missingOff = await DeactivateAsync(999999);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await RowAsync(id))["EndsAt"].ShouldBe(new DateTime(2020, 12, 31, 0, 0, 0, DateTimeKind.Unspecified));
        missing.Status.ShouldBe(HttpStatusCode.NotFound);
        missingOff.Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Only_a_deactivated_coupon_that_no_order_used_can_be_deleted()
    {
        var active = await CreatedIdAsync("PRUEBACUPBORRAACTIVO");
        var used = await CreatedIdAsync("PRUEBACUPBORRAUSADO");
        await DeactivateAsync(used);
        await database.ExecuteAsync($"""
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, IDCoupon, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat)
            VALUES (N'CUP-1', {_customer}, 1, {used}, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', '2030-01-01', 0, 0, 0, 0, 0, 0);
            """);

        var stillActive = await DeleteAsync(active);
        var usedByAnOrder = await DeleteAsync(used);
        var missing = await DeleteAsync(999999);

        stillActive.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Message(stillActive).ShouldBe("Only a deactivated coupon can be deleted.");
        usedByAnOrder.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Message(usedByAnOrder).ShouldBe("A coupon that an order used cannot be deleted; it stays deactivated.");
        missing.Status.ShouldBe(HttpStatusCode.NotFound);
        (await RowAsync(active))["IsActive"].ShouldBe(true);
        (await RowAsync(used))["IsActive"].ShouldBe(false);
    }

    [Fact]
    public async Task Deleting_removes_the_coupon_takes_it_off_the_carts_and_records_it_like_the_procedure_does()
    {
        var id = await CreatedIdAsync("PRUEBACUPBORRA");
        var theirs = await ByProcedureAsync("PRUEBACUPBORRAPROC");
        await database.ExecuteAsync($"INSERT INTO dbo.Carts (IDUser, Status, IDCoupon) VALUES ({_customer}, N'Active', {id});");
        await DeactivateAsync(id);
        await database.QueryAsync(
            "EXEC dbo.SP_Coupons_Deactivate @IDActor = @user, @IDCoupon = @id; EXEC dbo.SP_Coupons_Delete @IDActor = @user, @IDCoupon = @id",
            ("@user", _administrator), ("@id", theirs));

        var reply = await DeleteAsync(id);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("DELETE", $"{Path}/{id}/permanent", 200, reply.Body).ShouldBeEmpty();
        reply.Body!["deleted"]!.GetValue<bool>().ShouldBeTrue();
        (await database.QueryAsync("SELECT 1 AS Found FROM dbo.Coupons WHERE IDCoupon = @id", ("@id", id))).ShouldBeEmpty();
        var carts = await database.QueryAsync("SELECT IDCoupon FROM dbo.Carts WHERE IDUser = @user", ("@user", _customer));
        carts.ShouldHaveSingleItem()["IDCoupon"].ShouldBeNull();
        var mine = (await AuditAsync(id))[^1];
        var other = (await AuditAsync(theirs))[^1];
        mine["Action"].ShouldBe(other["Action"]);
        mine["NewValue"].ShouldBe(other["NewValue"]);
        SameEntry((string?)mine["PreviousValue"], (string?)other["PreviousValue"], id, "PRUEBACUPBORRA")
            .ShouldBeTrue($"{mine["PreviousValue"]} / {other["PreviousValue"]}");
    }

    private async Task SeedListAsync()
    {
        await database.ExecuteAsync("""
            INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, UsageCount, IsActive) VALUES
              (N'PRUEBACUPVIGENTE',   N'FixedAmount', 5.00,  0.00,  '2030-01-01', '2030-12-31', NULL, 0, 1),
              (N'PRUEBACUPFUTURO',    N'Percentage',  12.50, 25.00, '2031-01-01', '2031-12-31', 10,   0, 1),
              (N'PRUEBACUPPASADO',    N'FixedAmount', 3.00,  0.00,  '2020-01-01', '2020-12-31', NULL, 0, 1),
              (N'PRUEBACUPAGOTADO',   N'FixedAmount', 2.00,  0.00,  '2030-01-01', '2030-12-31', 4,    4, 1),
              (N'PRUEBACUPAPAGADO',   N'FixedAmount', 1.00,  0.00,  '2030-01-01', '2030-12-31', NULL, 0, 0),
              (N'PRUEBACUPAPAGPASAD', N'FixedAmount', 1.00,  0.00,  '2020-01-01', '2020-12-31', NULL, 0, 0);
            """);
    }

    private static readonly DateTimeOffset Now = new(2030, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private async Task<List<JsonNode?>> ListedAsync(string query)
    {
        var page = await ApiClient.GetAsync(database, $"{Path}?size=100{query}", Token, new FixedClock(Now));
        page.Status.ShouldBe(HttpStatusCode.OK);
        return [.. page.Body!["items"]!.AsArray().Where(item => item!["code"]!.GetValue<string>().StartsWith("PRUEBACUP", StringComparison.Ordinal))];
    }

    private async Task<JsonArray> ByProcedureListAsync(string arguments)
    {
        var rows = await database.QueryAsync($"EXEC dbo.SP_Coupons_List {arguments}, @Now = '2030-06-01T12:00:00', @PageSize = 100");
        return Oracle.Rows(rows.Where(row => ((string)row["Code"]!).StartsWith("PRUEBACUP", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("", "@IncludeInactive = 0")]
    [InlineData("&includeInactive=true", "@IncludeInactive = 1")]
    [InlineData("&includeInactive=false", "@IncludeInactive = 0")]
    [InlineData("&status=All", "@Status = 'All'")]
    [InlineData("&status=Active", "@Status = 'Active'")]
    [InlineData("&status=Inactive", "@Status = 'Inactive'")]
    [InlineData("&status=Expired", "@Status = 'Expired'")]
    [InlineData("&status=Active&includeInactive=true", "@Status = 'Active', @IncludeInactive = 1")]
    public async Task Lists_the_coupons_with_their_status_like_the_procedure_does(string query, string arguments)
    {
        await SeedListAsync();

        var mine = await ListedAsync(query);
        var theirs = await ByProcedureListAsync(arguments);

        mine.Count.ShouldBeGreaterThan(0);
        Oracle.SameJson(new JsonArray([.. mine.Select(item => item!.DeepClone())]), theirs).ShouldBeTrue($"{new JsonArray([.. mine.Select(item => item!.DeepClone())])} / {theirs}");
    }

    [Fact]
    public async Task Each_status_of_the_list_is_what_the_dates_and_the_uses_say()
    {
        await SeedListAsync();

        var all = (await ListedAsync("&status=All")).ToDictionary(item => item!["code"]!.GetValue<string>(), item => item!["status"]!.GetValue<string>());

        all["PRUEBACUPVIGENTE"].ShouldBe("Active");
        all["PRUEBACUPFUTURO"].ShouldBe("NotStarted");
        all["PRUEBACUPPASADO"].ShouldBe("Expired");
        all["PRUEBACUPAGOTADO"].ShouldBe("Exhausted");
        all["PRUEBACUPAPAGADO"].ShouldBe("Inactive");
        (await ListedAsync("&status=Active")).Select(item => item!["code"]!.GetValue<string>()).ShouldBe(["PRUEBACUPVIGENTE"]);
        (await ListedAsync("&status=Expired")).Select(item => item!["code"]!.GetValue<string>()).ShouldBe(["PRUEBACUPPASADO"]);
    }

    [Fact]
    public async Task The_list_is_a_page_newest_first_that_fits_the_contract()
    {
        await SeedListAsync();

        var page = await ApiClient.GetAsync(database, $"{Path}?status=All&page=2&size=2", Token, new FixedClock(Now));

        page.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("GET", Path, 200, page.Body).ShouldBeEmpty();
        page.Body!["page"]!.GetValue<int>().ShouldBe(2);
        page.Body["size"]!.GetValue<int>().ShouldBe(2);
        page.Body["total"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(6);
        var ids = page.Body["items"]!.AsArray().Select(item => item!["idCoupon"]!.GetValue<int>()).ToList();
        ids.Count.ShouldBe(2);
        ids.ShouldBe([.. ids.OrderByDescending(id => id)]);
        var first = (await ApiClient.GetAsync(database, $"{Path}?status=All&page=1&size=2", Token)).Body!["items"]!.AsArray();
        first[^1]!["idCoupon"]!.GetValue<int>().ShouldBeGreaterThan(ids[0]);
    }

    [Theory]
    [InlineData("?status=Bogus")]
    [InlineData("?status=active")]
    [InlineData("?includeInactive=yes")]
    [InlineData("?page=0")]
    [InlineData("?size=101")]
    public async Task Refuses_a_query_that_does_not_fit_the_contract(string query)
    {
        var reply = await ApiClient.GetAsync(database, Path + query, Token);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("VALIDATION_ERROR");
    }

    [Theory]
    [InlineData("INSERT INTO dbo.VW_Coupon_Creations (Code, Type, Value, StartsAt, EndsAt) VALUES (N'PRUEBACUPAPP', N'FixedAmount', 1.00, '2030-01-01', '2030-02-01')", true)]
    [InlineData("INSERT INTO dbo.Coupons (Code, Type, Value, StartsAt, EndsAt) VALUES (N'PRUEBACUPAPP2', N'FixedAmount', 1.00, '2030-01-01', '2030-02-01')", false)]
    [InlineData("INSERT INTO dbo.Coupons (Code, Type, Value, StartsAt, EndsAt, UsageCount) VALUES (N'PRUEBACUPAPP3', N'FixedAmount', 1.00, '2030-01-01', '2030-02-01', 3)", false)]
    [InlineData("UPDATE dbo.Coupons SET IsActive = IsActive WHERE Code = N'PRUEBACUPNADA'", true)]
    [InlineData("UPDATE dbo.Coupons SET Code = Code WHERE Code = N'PRUEBACUPNADA'", false)]
    [InlineData("UPDATE dbo.Coupons SET UsageCount = UsageCount WHERE Code = N'PRUEBACUPNADA'", true)]
    [InlineData("DELETE FROM dbo.Coupons WHERE Code = N'PRUEBACUPNADA'", true)]
    [InlineData("UPDATE dbo.Carts SET IDCoupon = NULL WHERE IDCoupon = -1", true)]
    [InlineData("UPDATE dbo.Carts SET CreatedAt = CreatedAt WHERE IDCoupon = -1", false)]
    [InlineData("DELETE FROM dbo.CouponUsages", false)]
    [InlineData("INSERT INTO dbo.CouponUsages (IDCoupon, IDUser, IDOrder, DiscountAmount) SELECT 1, 1, 1, 1 WHERE 1 = 0", true)]
    public async Task The_application_account_writes_only_what_the_administration_needs(string statement, bool allowed)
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

    [Fact]
    public async Task A_coupon_is_created_through_a_view_that_has_no_column_for_the_uses()
    {
        var error = await database.AsApplicationAsync(
            "INSERT INTO dbo.VW_Coupon_Creations (Code, Type, Value, StartsAt, EndsAt, UsageCount) VALUES (N'PRUEBACUPAPP4', N'FixedAmount', 1.00, '2030-01-01', '2030-02-01', 3)");

        error.ShouldNotBeNull().ShouldContain("UsageCount");
    }
}
