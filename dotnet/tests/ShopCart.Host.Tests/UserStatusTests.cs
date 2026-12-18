// Nombres de cuentas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>PATCH /api/v1/admin/users/{id}</c>: activar o desactivar una cuenta. Deja la base como <c>SP_Users_SetStatus</c>, que
/// reemplaza (sesiones revocadas, bloqueo limpio y bitácora incluidos), con los códigos de error de Express.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class UserStatusTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/users";

    private int _administrator;
    private long _auditBefore;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@estado.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'admin@estado.test', N'x', N'Admin de estado');
            UPDATE dbo.Users SET IDRole = 3, IsActive = 1 WHERE Email = N'admin@estado.test';
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@estado.test'"))[0]["IDUser"]!;
        _auditBefore = (long)(await database.QueryAsync("SELECT ISNULL(MAX(IDAuditLog), 0) AS Last FROM dbo.AuditLog"))[0]["Last"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string NewKey() => $"prueba-{Guid.NewGuid():N}";

    private static string Body(bool isActive) => new JsonObject { ["isActive"] = isActive }.ToJsonString();

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private Task<ApiWriteResponse> SetAsync(int id, bool isActive, string? token = null) =>
        ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{id}", token ?? Token, Body(isActive), NewKey());

    /// <summary>Una cuenta de cliente con dos sesiones abiertas y, si se pide, bloqueada por intentos fallidos.</summary>
    private async Task<int> NewAccountAsync(bool locked = false)
    {
        var email = $"estado-{Guid.NewGuid():N}@cuentas.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'{email}', N'x', N'Cuenta de estado');
            DECLARE @id INT = SCOPE_IDENTITY();
            INSERT INTO dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt)
            SELECT @id, NEWID(), LOWER(CONVERT(CHAR(64), HASHBYTES('SHA2_256', CONVERT(VARCHAR(40), NEWID())), 2)), DATEADD(DAY, 1, SYSUTCDATETIME())
            FROM (VALUES (1), (2)) AS two (n);
            {(locked ? "UPDATE dbo.Users SET FailedAttempts = 5, LockedUntil = DATEADD(HOUR, 1, SYSUTCDATETIME()) WHERE IDUser = @id;" : string.Empty)}
            """);
        return (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!;
    }

    private async Task<Dictionary<string, object?>> StateAsync(int id) =>
        (await database.QueryAsync(
            """
            SELECT u.IsActive, u.FailedAttempts, CAST(CASE WHEN u.LockedUntil IS NULL THEN 0 ELSE 1 END AS BIT) AS Locked,
                   (SELECT COUNT(*) FROM dbo.RefreshTokens WHERE IDUser = u.IDUser AND RevokedAt IS NULL) AS OpenSessions
            FROM dbo.Users AS u WHERE u.IDUser = @id
            """,
            ("@id", id)))[0];

    private Task<IReadOnlyList<Dictionary<string, object?>>> AuditAsync(int id) =>
        database.QueryAsync(
            "SELECT Action, PreviousValue, NewValue, IDUser FROM dbo.AuditLog WHERE Module = N'Users' AND EntityName = N'User' AND EntityKey = @id AND IDAuditLog > @after ORDER BY IDAuditLog",
            ("@id", id.ToString(CultureInfo.InvariantCulture)), ("@after", _auditBefore));

    private Task ByProcedureAsync(int id, bool isActive) =>
        database.ExecuteAsync($"EXEC dbo.SP_Users_SetStatus @IDActor = {_administrator}, @IDUser = {id}, @IsActive = {(isActive ? 1 : 0)}");

    [Fact]
    public async Task Only_an_administrator_can_change_the_status()
    {
        var anonymous = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/1", json: Body(false), key: NewKey());
        var operatorReply = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/1", TestTokens.Sign("Operator"), Body(false), NewKey());

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorReply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_token_of_an_account_that_is_no_longer_an_administrator_changes_nothing()
    {
        var target = await NewAccountAsync();
        await database.ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE Email = N'admin@estado.test'");

        var reply = await SetAsync(target, false);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await StateAsync(target))["IsActive"].ShouldBe(true);
    }

    [Fact]
    public async Task Deactivating_revokes_every_session_and_records_it_like_the_stored_procedure_does()
    {
        var mine = await NewAccountAsync();
        var theirs = await NewAccountAsync();

        var reply = await SetAsync(mine, false);
        await ByProcedureAsync(theirs, false);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PATCH", $"{Path}/{mine}", 200, reply.Body).ShouldBeEmpty();
        reply.Body!["idUser"]!.GetValue<int>().ShouldBe(mine);
        reply.Body["isActive"]!.GetValue<bool>().ShouldBeFalse();
        var state = await StateAsync(mine);
        state["IsActive"].ShouldBe(false);
        state["OpenSessions"].ShouldBe(0);
        state["OpenSessions"].ShouldBe((await StateAsync(theirs))["OpenSessions"]);

        var mineAudit = (await AuditAsync(mine)).ShouldHaveSingleItem();
        var theirAudit = (await AuditAsync(theirs)).ShouldHaveSingleItem();
        mineAudit["Action"].ShouldBe(theirAudit["Action"]);
        mineAudit["IDUser"].ShouldBe(_administrator);
        Oracle.SameJson(JsonNode.Parse((string)mineAudit["PreviousValue"]!), JsonNode.Parse((string)theirAudit["PreviousValue"]!)).ShouldBeTrue();
        Oracle.SameJson(JsonNode.Parse((string)mineAudit["NewValue"]!), JsonNode.Parse((string)theirAudit["NewValue"]!)).ShouldBeTrue();
    }

    [Fact]
    public async Task Reactivating_clears_the_lock_and_leaves_the_sessions_alone()
    {
        var mine = await NewAccountAsync(locked: true);
        var theirs = await NewAccountAsync(locked: true);
        await SetAsync(mine, false);
        await ByProcedureAsync(theirs, false);

        var reply = await SetAsync(mine, true);
        await ByProcedureAsync(theirs, true);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var state = await StateAsync(mine);
        state["IsActive"].ShouldBe(true);
        state["FailedAttempts"].ShouldBe(0);
        state["Locked"].ShouldBe(false);
        state["OpenSessions"].ShouldBe(0);
        state.Select(pair => pair.Value).ShouldBe((await StateAsync(theirs)).Select(pair => pair.Value));
        (await AuditAsync(mine)).Select(entry => (string)entry["NewValue"]!).ShouldBe(["{\"IsActive\":false}", "{\"IsActive\":true}"]);
    }

    [Fact]
    public async Task Repeating_the_same_status_changes_nothing_and_records_nothing()
    {
        var target = await NewAccountAsync();

        var already = await SetAsync(target, true);
        await SetAsync(target, false);
        var again = await SetAsync(target, false);

        already.Status.ShouldBe(HttpStatusCode.OK);
        again.Status.ShouldBe(HttpStatusCode.OK);
        again.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
        (await AuditAsync(target)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task An_administrator_cannot_deactivate_their_own_account()
    {
        var reply = await SetAsync(_administrator, false);
        var same = await SetAsync(_administrator, true);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        same.Status.ShouldBe(HttpStatusCode.OK);
        (await StateAsync(_administrator))["IsActive"].ShouldBe(true);
        (await AuditAsync(_administrator)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound, "NOT_FOUND")]
    [InlineData("0", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    [InlineData("abc", HttpStatusCode.BadRequest, "VALIDATION_ERROR")]
    public async Task Cannot_change_what_does_not_exist(string id, HttpStatusCode status, string code)
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{id}", Token, Body(false), NewKey());

        reply.Status.ShouldBe(status);
        Code(reply).ShouldBe(code);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"isActive":"false"}""")]
    [InlineData("""{"isActive":null}""")]
    [InlineData("""{"isActive":0}""")]
    public async Task Says_that_is_active_must_be_a_boolean(string body)
    {
        var target = await NewAccountAsync();

        var reply = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{target}", Token, body, NewKey());

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain("isActive");
        (await StateAsync(target))["IsActive"].ShouldBe(true);
    }

    [Fact]
    public async Task Refuses_a_body_that_is_not_json_and_a_request_without_an_idempotency_key()
    {
        var target = await NewAccountAsync();

        var broken = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{target}", Token, "{", NewKey());
        var withoutKey = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{target}", Token, Body(false));

        broken.Status.ShouldBe(HttpStatusCode.BadRequest);
        withoutKey.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(withoutKey).ShouldBe("IDEMPOTENCY_KEY_REQUIRED");
        (await StateAsync(target))["IsActive"].ShouldBe(true);
    }

    [Fact]
    public async Task Answers_a_repeated_key_with_the_first_reply_without_changing_anything_twice()
    {
        var target = await NewAccountAsync();
        var key = NewKey();

        var first = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{target}", Token, Body(false), key);
        var second = await ApiClient.SendAsync(database, HttpMethod.Patch, $"{Path}/{target}", Token, Body(false), key);

        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Status.ShouldBe(HttpStatusCode.OK);
        (await AuditAsync(target)).Count.ShouldBe(1);
    }

    // Las sentencias de arriba tal como las manda EF: la cuenta de la aplicación solo puede tocar estas columnas (V0034)
    [Theory]
    [InlineData("SELECT CAST(IsActive AS BIT) FROM dbo.Users WITH (UPDLOCK, ROWLOCK) WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET IsActive = 1, FailedAttempts = 0, LockedUntil = NULL WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET IsActive = 0 WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET RevokedAt = SYSUTCDATETIME() WHERE IDUser = 0 AND RevokedAt IS NULL")]
    public async Task The_application_account_can_write_what_this_change_needs(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("UPDATE dbo.Users SET IDRole = 3 WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET PasswordHash = N'x' WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET Email = Email WHERE IDUser = 0")]
    [InlineData("DELETE FROM dbo.Users WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET IDUser = IDUser WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET TokenHash = TokenHash WHERE IDUser = 0")]
    [InlineData("DELETE FROM dbo.RefreshTokens WHERE IDUser = 0")]
    public async Task The_application_account_cannot_write_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
