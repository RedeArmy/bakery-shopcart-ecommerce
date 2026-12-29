// Nombres y correos de prueba en español, y un token de prueba: no se revisan con el diccionario
// cspell:disable
using System.Net;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>GET /api/v1/admin/users</c>: la lista de cuentas del administrador. Devuelve lo mismo que <c>SP_Users_List</c>, no muestra a los
/// invitados ni el hash de la contraseña, y solo la ve un administrador.
/// </summary>
[Trait("Category", "Database")]
public sealed class ListUsersTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/users";

    private static string Administrator => TestTokens.Sign();

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("DELETE FROM dbo.Users WHERE Email LIKE N'%@listusers.test';");
        await database.ExecuteAsync("""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, Phone, IsActive, LockedUntil, CreatedAt, IsGuest) VALUES
              (3, N'rosa@listusers.test',   N'hash-secreto-1', N'Rosa Administradora', N'5555-0001', 1, NULL,                     '2026-03-01T10:00:00.120', 0),
              (2, N'luis@listusers.test',   N'hash-secreto-2', N'Luis Operador',       NULL,        1, NULL,                     '2026-03-02T10:00:00.000', 0),
              (1, N'ana@listusers.test',    N'hash-secreto-3', N'Ana Clienta',         N'5555-0003', 1, NULL,                    '2026-03-03T10:00:00.450', 0),
              (1, N'beto@listusers.test',   N'hash-secreto-4', N'Beto Cliente',        NULL,        0, NULL,                     '2026-03-04T10:00:00.000', 0),
              (1, N'celia@listusers.test',  N'hash-secreto-5', N'Celia Bloqueada',     NULL,        1, '2099-01-01T00:00:00.500', '2026-03-05T10:00:00.000', 0),
              (1, N'invitado@listusers.test', N'', N'Invitado de paso',                NULL,        1, NULL,                     '2026-03-06T10:00:00.000', 1);
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    public static TheoryData<string, string> Searches => new()
    {
        { "", "" },
        { "?search=listusers.test", "@Search = N'listusers.test'" },
        { "?search=ROSA", "@Search = N'ROSA'" },
        { "?search=cliente", "@Search = N'cliente'" },
        { "?role=1", "@IDRole = 1" },
        { "?role=3", "@IDRole = 3" },
        { "?active=false", "@IsActive = 0" },
        { "?active=true&role=1&search=listusers", "@IsActive = 1, @IDRole = 1, @Search = N'listusers'" },
        { "?size=2&page=2", "@PageSize = 2, @PageNumber = 2" },
        { "?size=2&page=1&search=listusers.test", "@PageSize = 2, @PageNumber = 1, @Search = N'listusers.test'" },
        { "?search=%25", "@Search = N'%'" },
    };

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task Answers_what_the_stored_procedure_answers_for_the_same_filters(string queryString, string arguments)
    {
        var reply = await ApiClient.GetAsync(database, Path + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var rows = await database.QueryAsync($"EXEC dbo.SP_Users_List{(arguments.Length == 0 ? string.Empty : " " + arguments)}");
        var expected = Oracle.Rows(rows);
        Oracle.SameJson(reply.Body!["items"], expected).ShouldBeTrue($"Served: {reply.Body["items"]}\nExpected: {expected.ToJsonString()}");
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Counts_every_match_not_only_the_page_and_keeps_the_total_past_the_last_page()
    {
        var first = await ApiClient.GetAsync(database, Path + "?search=listusers.test&size=2", Administrator);
        var past = await ApiClient.GetAsync(database, Path + "?search=listusers.test&size=2&page=9", Administrator);

        // Cinco cuentas reales de la prueba: el invitado no cuenta
        first.Body!["total"]!.GetValue<int>().ShouldBe(5);
        first.Body["items"]!.AsArray().Count.ShouldBe(2);
        past.Body!["items"]!.AsArray().ShouldBeEmpty();
        past.Body["total"]!.GetValue<int>().ShouldBe(5);
        past.Body["page"]!.GetValue<int>().ShouldBe(9);
    }

    [Fact]
    public async Task Sorts_by_creation_newest_first_and_leaves_out_the_guests()
    {
        var reply = await ApiClient.GetAsync(database, Path + "?search=listusers.test", Administrator);

        reply.Body!["items"]!.AsArray().Select(user => (string)user!["email"]!)
            .ShouldBe(["celia@listusers.test", "beto@listusers.test", "ana@listusers.test", "luis@listusers.test", "rosa@listusers.test"]);
    }

    [Fact]
    public async Task Writes_the_dates_like_express_and_never_shows_the_password_hash()
    {
        var reply = await ApiClient.GetAsync(database, Path + "?search=celia", Administrator);

        var celia = reply.Body!["items"]!.AsArray().Single(user => (string)user!["email"]! == "celia@listusers.test")!.AsObject();
        ((string)celia["lockedUntil"]!).ShouldBe("2099-01-01T00:00:00.500Z");
        ((string)celia["createdAt"]!).ShouldBe("2026-03-05T10:00:00.000Z");
        celia["roleName"]!.GetValue<string>().ShouldBe("Customer");
        celia.Select(pair => pair.Key).Order().ShouldBe(["createdAt", "email", "fullName", "idRole", "idUser", "isActive", "lockedUntil", "phone", "roleName"]);
        reply.Body.ToJsonString().ShouldNotContain("hash-secreto");
        var rosa = (await ApiClient.GetAsync(database, Path + "?search=rosa@listusers.test", Administrator)).Body!["items"]![0]!.AsObject();
        ((string)rosa["createdAt"]!).ShouldBe("2026-03-01T10:00:00.120Z");
        rosa["lockedUntil"].ShouldBeNull();
    }

    [Theory]
    [InlineData("?role=9", "role")]
    [InlineData("?role=0", "role")]
    [InlineData("?role=x", "role")]
    [InlineData("?active=maybe", "active")]
    [InlineData("?size=0", "size")]
    [InlineData("?size=101", "size")]
    [InlineData("?page=0", "page")]
    public async Task Answers_400_with_the_error_of_the_contract_to_a_filter_that_does_not_fit(string queryString, string field)
    {
        var reply = await ApiClient.GetAsync(database, Path + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("VALIDATION_ERROR");
        reply.Body["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldContain(field);
        OpenApiContract.Load().Check("GET", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Rejects_a_search_longer_than_100_characters()
    {
        var reply = await ApiClient.GetAsync(database, Path + "?search=" + new string('a', 101), Administrator);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Answers_401_without_a_token_or_with_a_bad_one_and_403_to_a_role_that_does_not_reach()
    {
        var anonymous = await ApiClient.GetAsync(database, Path);
        var forged = await ApiClient.GetAsync(database, Path, TestTokens.Sign(secret: "another-secret-that-is-long-enough-0000000"));
        var operatorRole = await ApiClient.GetAsync(database, Path, TestTokens.Sign(role: "Operator"));
        var customer = await ApiClient.GetAsync(database, Path, TestTokens.Sign(role: "Customer"));

        ((string)anonymous.Body!["error"]!["code"]!).ShouldBe("UNAUTHENTICATED");
        ((string)forged.Body!["error"]!["code"]!).ShouldBe("TOKEN_INVALID");
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
        customer.Status.ShouldBe(HttpStatusCode.Forbidden);
        OpenApiContract.Load().Check("GET", Path, 403, customer.Body).ShouldBeEmpty();
    }

}
