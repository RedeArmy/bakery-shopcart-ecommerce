// Nombres y contraseñas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>POST /api/v1/auth/refresh</c> y <c>POST /api/v1/auth/logout</c>: la rotación del token de refresco, la detección de reutilización
/// y el cierre de sesión, que antes eran <c>SP_Tokens_Rotate</c> y <c>SP_Tokens_RevokeFamily</c>.
/// </summary>
[Trait("Category", "Database")]
public sealed class SessionTokenTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Refresh = "/api/v1/auth/refresh";
    private const string Logout = "/api/v1/auth/logout";
    private const string Password = "una-clave-larga";

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string Cookie(string token) => $"refreshToken={token}";

    private static string Hash(string token) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestTokens.Pepper), Encoding.UTF8.GetBytes(token)));

    private Task<ApiWriteResponse> RefreshAsync(string? cookie = null, string? json = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Refresh, json: json, cookie: cookie);

    /// <summary>Una cuenta que inicia sesión: devuelve su identificador y el token de refresco de esa sesión.</summary>
    private async Task<(int Id, string Token)> SessionAsync(bool active = true)
    {
        var email = $"refresco-{Guid.NewGuid():N}@sesiones.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
            VALUES (1, N'{email}', N'{await Argon2idPasswordHasher.HashAsync(Password)}', N'Ana López')
            """);
        var id = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!;
        var signedIn = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/login", json: new JsonObject { ["email"] = email, ["password"] = Password }.ToJsonString());
        signedIn.Status.ShouldBe(HttpStatusCode.OK);
        if (!active)
        {
            await database.ExecuteAsync($"UPDATE dbo.Users SET IsActive = 0 WHERE IDUser = {id}");
        }

        return (id, signedIn.Body!["refreshToken"]!.GetValue<string>());
    }

    private Task<IReadOnlyList<Dictionary<string, object?>>> TokensAsync(int id) =>
        database.QueryAsync("SELECT IDRefreshToken, IDFamily, TokenHash, RevokedAt, IDReplacedBy FROM dbo.RefreshTokens WHERE IDUser = @id ORDER BY IDRefreshToken", ("@id", id));

    private static bool Cleared(ApiWriteResponse reply) =>
        reply.SetCookies.ShouldNotBeNull().Any(cookie => cookie.StartsWith("refreshToken=;", StringComparison.Ordinal) && cookie.Contains("1970", StringComparison.Ordinal));

    [Fact]
    public async Task Rotates_the_token_from_the_cookie_alone_like_the_browser_does()
    {
        var (id, first) = await SessionAsync();

        var reply = await RefreshAsync(Cookie(first));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", Refresh, 200, reply.Body).ShouldBeEmpty();
        var second = reply.Body!["refreshToken"]!.GetValue<string>();
        second.ShouldNotBe(first);
        reply.Body["user"]!["idUser"]!.GetValue<int>().ShouldBe(id);
        reply.SetCookies.ShouldNotBeNull().ShouldHaveSingleItem().ShouldStartWith($"refreshToken={second};");

        var tokens = await TokensAsync(id);
        tokens.Count.ShouldBe(2);
        tokens[0]["RevokedAt"].ShouldNotBeNull();
        tokens[0]["IDReplacedBy"].ShouldBe(tokens[1]["IDRefreshToken"]);
        tokens[1]["RevokedAt"].ShouldBeNull();
        tokens[1]["TokenHash"].ShouldBe(Hash(second));
        tokens[1]["IDFamily"].ShouldBe(tokens[0]["IDFamily"]);
    }

    [Fact]
    public async Task A_token_in_the_body_wins_over_the_ambient_cookie()
    {
        var (_, fromBody) = await SessionAsync();
        var (_, fromCookie) = await SessionAsync();

        var reply = await RefreshAsync(Cookie(fromCookie), new JsonObject { ["refreshToken"] = fromBody }.ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await database.QueryAsync("SELECT RevokedAt FROM dbo.RefreshTokens WHERE TokenHash = @hash", ("@hash", Hash(fromBody))))[0]["RevokedAt"].ShouldNotBeNull();
        (await database.QueryAsync("SELECT RevokedAt FROM dbo.RefreshTokens WHERE TokenHash = @hash", ("@hash", Hash(fromCookie))))[0]["RevokedAt"].ShouldBeNull();
    }

    // Reusar un token ya rotado indica que fue robado: se cierra toda la familia, igual que SP_Tokens_Rotate
    [Fact]
    public async Task Reusing_a_rotated_token_revokes_the_whole_family_like_the_stored_procedure_does()
    {
        var (mine, firstMine) = await SessionAsync();
        var (theirs, firstTheirs) = await SessionAsync();
        var renewed = await RefreshAsync(Cookie(firstMine));
        await database.ExecuteAsync($"""
            DECLARE @outcome VARCHAR(20), @nextHash CHAR(64) = '{new string('a', 64)}';
            EXEC dbo.SP_Tokens_Rotate @TokenHash = '{Hash(firstTheirs)}', @NewTokenHash = @nextHash, @NewExpiresAt = '2099-01-01', @Outcome = @outcome OUTPUT;
            EXEC dbo.SP_Tokens_Rotate @TokenHash = '{Hash(firstTheirs)}', @NewTokenHash = '{new string('b', 64)}', @NewExpiresAt = '2099-01-01', @Outcome = @outcome OUTPUT;
            """);

        var reused = await RefreshAsync(Cookie(firstMine));
        var afterReuse = await RefreshAsync(Cookie(renewed.Body!["refreshToken"]!.GetValue<string>()));

        reused.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reused).ShouldBe("REFRESH_TOKEN_REUSED");
        Cleared(reused).ShouldBeTrue();
        afterReuse.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(afterReuse).ShouldBe("REFRESH_TOKEN_REUSED");
        var (a, b) = (await TokensAsync(mine), await TokensAsync(theirs));
        a.Select(token => token["RevokedAt"] is not null).ShouldBe(b.Select(token => token["RevokedAt"] is not null));
        a.ShouldAllBe(token => token["RevokedAt"] != null);
    }

    [Fact]
    public async Task Two_renewals_at_once_with_the_same_token_let_one_through_and_close_the_family()
    {
        var (id, token) = await SessionAsync();

        var replies = await Task.WhenAll(RefreshAsync(Cookie(token)), RefreshAsync(Cookie(token)));

        replies.Count(reply => reply.Status == HttpStatusCode.OK).ShouldBe(1);
        var refused = replies.Single(reply => reply.Status != HttpStatusCode.OK);
        Code(refused).ShouldBe("REFRESH_TOKEN_REUSED");
        (await TokensAsync(id)).ShouldAllBe(row => row["RevokedAt"] != null);
    }

    [Fact]
    public async Task Refuses_an_unknown_token_and_an_expired_one_and_clears_the_cookie()
    {
        var (id, token) = await SessionAsync();
        var unknown = await RefreshAsync(Cookie(new string('x', 64)));
        await database.ExecuteAsync($"UPDATE dbo.RefreshTokens SET ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE IDUser = {id}");

        var expired = await RefreshAsync(Cookie(token));

        foreach (var reply in new[] { unknown, expired })
        {
            reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
            Code(reply).ShouldBe("REFRESH_TOKEN_INVALID");
            Cleared(reply).ShouldBeTrue();
        }

        (await TokensAsync(id)).ShouldAllBe(row => row["RevokedAt"] == null);
    }

    [Fact]
    public async Task A_deactivated_account_cannot_renew_and_its_family_is_closed()
    {
        var (id, token) = await SessionAsync(active: false);

        var reply = await RefreshAsync(Cookie(token));

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("REFRESH_TOKEN_INVALID");
        (await TokensAsync(id)).ShouldAllBe(row => row["RevokedAt"] != null);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("refreshToken=short", null)]
    [InlineData(null, """{"refreshToken":"short"}""")]
    [InlineData(null, """{"refreshToken":12345678901234567890}""")]
    [InlineData(null, """{}""")]
    public async Task Says_that_the_token_is_missing_or_malformed(string? cookie, string? json)
    {
        var reply = await RefreshAsync(cookie, json);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain("refreshToken");
    }

    [Fact]
    public async Task Refuses_a_body_that_is_not_json()
    {
        var reply = await RefreshAsync(json: "{");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_JSON");
    }

    [Fact]
    public async Task Allows_twenty_renewals_a_minute_and_then_answers_429()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 21; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Refresh);
            request.Headers.TryAddWithoutValidation("Cookie", Cookie(new string('x', 64)));
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(20).ShouldAllBe(status => status == HttpStatusCode.Unauthorized);
        statuses[20].ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Signing_out_revokes_the_family_of_that_token_only()
    {
        var (id, token) = await SessionAsync();
        var renewed = await RefreshAsync(Cookie(token));
        var current = renewed.Body!["refreshToken"]!.GetValue<string>();
        // Otra sesión de la misma cuenta, en otro dispositivo: no se cierra
        await database.ExecuteAsync($"INSERT INTO dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt) VALUES ({id}, NEWID(), '{new string('c', 64)}', DATEADD(DAY, 1, SYSUTCDATETIME()))");

        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, Logout, cookie: Cookie(current));

        reply.Status.ShouldBe(HttpStatusCode.NoContent);
        Cleared(reply).ShouldBeTrue();
        var tokens = await TokensAsync(id);
        tokens.Count(row => row["RevokedAt"] is null).ShouldBe(1);
        tokens.Single(row => row["RevokedAt"] is null)["TokenHash"].ShouldBe(new string('c', 64));
        (await RefreshAsync(Cookie(current))).Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Signing_out_with_a_token_in_the_body_works_and_repeating_it_is_not_an_error()
    {
        var (_, token) = await SessionAsync();
        var body = new JsonObject { ["refreshToken"] = token }.ToJsonString();

        var first = await ApiClient.SendAsync(database, HttpMethod.Post, Logout, json: body);
        var again = await ApiClient.SendAsync(database, HttpMethod.Post, Logout, json: body);

        first.Status.ShouldBe(HttpStatusCode.NoContent);
        again.Status.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Signing_out_without_a_token_or_with_an_unknown_one_only_clears_the_cookie()
    {
        var none = await ApiClient.SendAsync(database, HttpMethod.Post, Logout);
        var unknown = await ApiClient.SendAsync(database, HttpMethod.Post, Logout, cookie: Cookie(new string('x', 64)));
        var malformed = await ApiClient.SendAsync(database, HttpMethod.Post, Logout, cookie: Cookie("short"));

        none.Status.ShouldBe(HttpStatusCode.NoContent);
        Cleared(none).ShouldBeTrue();
        unknown.Status.ShouldBe(HttpStatusCode.NoContent);
        malformed.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(malformed).ShouldBe("VALIDATION_ERROR");
    }
}
