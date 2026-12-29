// Datos de auditoría y nombres en español, y un instante de prueba: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Net.Http.Headers;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>GET /api/v1/admin/audit-log</c>: la bitácora del administrador. Devuelve lo mismo que <c>SP_Audit_Query</c>, con el identificador
/// como texto y los valores como el JSON guardado, y limita las consultas a 30 por minuto y por cuenta.
/// </summary>
[Trait("Category", "Database")]
public sealed class QueryAuditLogTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/audit-log";

    private static string Administrator => TestTokens.Sign();

    public async ValueTask InitializeAsync()
    {
        // La bitácora es inmutable y no se borra: las pruebas usan su propio módulo y leen solo lo suyo
        if ((await database.QueryAsync("SELECT 1 AS Found FROM dbo.AuditLog WHERE Module = N'AuditTest'")).Count > 0)
        {
            return;
        }

        await database.ExecuteAsync("""
            DELETE FROM dbo.Users WHERE Email = N'autor@auditlog.test';
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'autor@auditlog.test', N'x', N'Rosa Auditora');
            DECLARE @author INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'autor@auditlog.test');
            INSERT INTO dbo.AuditLog (Module, EntityName, EntityKey, Action, PreviousValue, NewValue, IDUser, CreatedAt) VALUES
              (N'AuditTest', N'Product', N'P-1', N'Create', NULL, N'{"name":"Pastel"}', @author, '2026-03-01T10:00:00.120'),
              (N'AuditTest', N'Product', N'P-1', N'Update', N'{"name":"Pastel"}', N'{"name":"Pastel grande"}', @author, '2026-03-02T10:00:00.000'),
              (N'AuditTest', N'Product', N'P-2', N'Deactivate', N'{"isActive":true}', N'{"isActive":false}', NULL, '2026-03-03T10:00:00.000'),
              (N'AuditTest', N'Coupon', N'C-9', N'StatusChange', N'{"status":"a"}', N'{"status":"b"}', @author, '2026-03-04T10:00:00.999'),
              (N'AuditTest', N'Coupon', N'C-9', N'Update', NULL, NULL, NULL, '2026-03-05T10:00:00.000');
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public static TheoryData<string, string> Searches => new()
    {
        { "?module=AuditTest", "@Module = N'AuditTest'" },
        { "?module=AuditTest&entityKey=P-1", "@Module = N'AuditTest', @EntityKey = N'P-1'" },
        { "?module=audittest", "@Module = N'audittest'" },
        { "?module=AuditTest&entityKey=nada", "@Module = N'AuditTest', @EntityKey = N'nada'" },
        { "?module=AuditTest&from=2026-03-02T10:00:00Z", "@Module = N'AuditTest', @From = '2026-03-02T10:00:00'" },
        { "?module=AuditTest&to=2026-03-03T10:00:00Z", "@Module = N'AuditTest', @To = '2026-03-03T10:00:00'" },
        { "?module=AuditTest&from=2026-03-02T00:00:00Z&to=2026-03-05T00:00:00Z", "@Module = N'AuditTest', @From = '2026-03-02', @To = '2026-03-05'" },
        { "?module=AuditTest&from=2026-03-02T04:00:00-06:00&to=2026-03-04T04:00:00-06:00", "@Module = N'AuditTest', @From = '2026-03-02T10:00:00', @To = '2026-03-04T10:00:00'" },
        { "?module=AuditTest&size=2&page=2", "@Module = N'AuditTest', @PageSize = 2, @PageNumber = 2" },
        { "?module=AuditTest&from=2026-03-01T10:00:00.1239Z&to=2026-03-01T10:00:00.2Z", "@Module = N'AuditTest', @From = '2026-03-01T10:00:00.123', @To = '2026-03-01T10:00:00.200'" },
    };

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task Answers_what_the_stored_procedure_answers_for_the_same_filters(string queryString, string arguments)
    {
        var reply = await ApiClient.GetAsync(database, Path + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var rows = await database.QueryAsync($"EXEC dbo.SP_Audit_Query {arguments}");
        var expected = Oracle.Rows(rows);
        Oracle.SameJson(reply.Body!["items"], expected).ShouldBeTrue($"Served: {reply.Body["items"]}\nExpected: {expected.ToJsonString()}");
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Sends_the_identifier_as_text_the_values_as_stored_and_the_name_of_who_made_the_change()
    {
        var reply = await ApiClient.GetAsync(database, Path + "?module=AuditTest&entityKey=P-1", Administrator);

        var newest = reply.Body!["items"]![0]!.AsObject();
        newest["idAuditLog"]!.GetValueKind().ToString().ShouldBe("String");
        ((string)newest["action"]!).ShouldBe("Update");
        ((string)newest["previousValue"]!).ShouldBe("{\"name\":\"Pastel\"}");
        ((string)newest["newValue"]!).ShouldBe("{\"name\":\"Pastel grande\"}");
        ((string)newest["userName"]!).ShouldBe("Rosa Auditora");
        ((string)newest["createdAt"]!).ShouldBe("2026-03-02T10:00:00.000Z");
        var oldest = reply.Body["items"]![1]!.AsObject();
        oldest["previousValue"].ShouldBeNull();
        ((string)oldest["createdAt"]!).ShouldBe("2026-03-01T10:00:00.120Z");

        var withoutAuthor = (await ApiClient.GetAsync(database, Path + "?module=AuditTest&entityKey=P-2", Administrator)).Body!["items"]![0]!.AsObject();
        withoutAuthor["idUser"].ShouldBeNull();
        withoutAuthor["userName"].ShouldBeNull();
    }

    [Fact]
    public async Task Counts_every_match_and_keeps_the_total_past_the_last_page()
    {
        var first = await ApiClient.GetAsync(database, Path + "?module=AuditTest&size=2", Administrator);
        var past = await ApiClient.GetAsync(database, Path + "?module=AuditTest&size=2&page=9", Administrator);

        first.Body!["total"]!.GetValue<int>().ShouldBe(5);
        past.Body!["items"]!.AsArray().ShouldBeEmpty();
        past.Body["total"]!.GetValue<int>().ShouldBe(5);
    }

    [Theory]
    [InlineData("?from=2026-03-02T10:00:00Z&to=2026-03-02T10:00:00Z")]
    [InlineData("?from=2026-03-05T10:00:00Z&to=2026-03-01T10:00:00Z")]
    public async Task Answers_400_to_a_range_that_is_empty_or_reversed_like_the_procedure_does(string queryString)
    {
        var reply = await ApiClient.GetAsync(database, Path + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("INVALID_PARAMETER");
        OpenApiContract.Load().Check("GET", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("?from=2026-03-01", "from")]
    [InlineData("?from=2026-03-01T10:00:00", "from")]
    [InlineData("?to=ayer", "to")]
    [InlineData("?to=2026-03-01T10:00:00+0600", "to")]
    [InlineData("?module=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "module")]
    [InlineData("?entityKey=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "entityKey")]
    [InlineData("?size=0", "size")]
    [InlineData("?page=0", "page")]
    public async Task Answers_400_with_the_error_of_the_contract_to_a_filter_that_does_not_fit(string queryString, string field)
    {
        var reply = await ApiClient.GetAsync(database, Path + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("VALIDATION_ERROR");
        reply.Body["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldContain(field);
    }

    [Fact]
    public async Task Answers_401_without_a_token_or_with_a_bad_one_and_403_to_a_role_that_does_not_reach()
    {
        var anonymous = await ApiClient.GetAsync(database, Path);
        var forged = await ApiClient.GetAsync(database, Path, TestTokens.Sign(secret: "another-secret-that-is-long-enough-0000000"));
        var operatorRole = await ApiClient.GetAsync(database, Path, TestTokens.Sign(role: "Operator"));

        ((string)anonymous.Body!["error"]!["code"]!).ShouldBe("UNAUTHENTICATED");
        ((string)forged.Body!["error"]!["code"]!).ShouldBe("TOKEN_INVALID");
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Limits_the_queries_to_30_a_minute_for_each_account_and_not_for_the_whole_address()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        async Task<HttpResponseMessage> Ask(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Path + "?size=1");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        var first = TestTokens.Sign(subject: "7");
        var other = TestTokens.Sign(subject: "8");
        HttpResponseMessage last = new();
        for (var count = 1; count <= 30; count++)
        {
            last = await Ask(first);
            last.StatusCode.ShouldBe(HttpStatusCode.OK, $"request {count}");
        }

        last.Headers.GetValues("RateLimit-Limit").Single().ShouldBe("30");
        last.Headers.GetValues("RateLimit-Remaining").Single().ShouldBe("0");
        var rejected = await Ask(first);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Headers.Contains("Retry-After").ShouldBeTrue();
        // Otra cuenta, desde la misma dirección, tiene su propio contador
        (await Ask(other)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
