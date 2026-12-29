// Nombres y contraseñas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Un token de acceso deja de valer antes de vencer cuando su cuenta se desactiva, cierra sesión o reutiliza un token de refresco. Se
/// comprueba en las peticiones del personal y en las escrituras; las lecturas de un cliente siguen sin consultar la cuenta.
/// </summary>
[Trait("Category", "Database")]
public sealed class RevocableTokenTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string StaffRead = "/api/v1/admin/branches";
    private const string Write = "/api/v1/addresses";
    private const string CustomerRead = "/api/v1/auth/me";
    private const string Password = "una-clave-larga";

    private async Task<int> AccountAsync(int role)
    {
        var email = $"revocable-{Guid.NewGuid():N}@sesiones.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
            VALUES ({role}, N'{email}', N'{await Argon2idPasswordHasher.HashAsync(Password)}', N'Ana López')
            """);
        return (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!;
    }

    private async Task<(int Id, string Access, string Refresh)> SessionAsync()
    {
        var id = await AccountAsync(role: 1);
        var email = (string)(await database.QueryAsync("SELECT Email FROM dbo.Users WHERE IDUser = @id", ("@id", id)))[0]["Email"]!;
        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/login", json: new JsonObject { ["email"] = email, ["password"] = Password }.ToJsonString());
        reply.Status.ShouldBe(HttpStatusCode.OK);
        return (id, reply.Body!["accessToken"]!.GetValue<string>(), reply.Body["refreshToken"]!.GetValue<string>());
    }

    private static string Token(string role, int id, int? version = null) =>
        TestTokens.Sign(role, id.ToString(CultureInfo.InvariantCulture), version: version);

    private async Task<HttpStatusCode> StatusAsync(HttpMethod method, string path, string token) =>
        (await ApiClient.SendAsync(database, method, path, token, method == HttpMethod.Get ? null : "{}")).Status;

    private async Task<int> VersionAsync(int id) =>
        (int)(await database.QueryAsync("SELECT TokenVersion FROM dbo.Users WHERE IDUser = @id", ("@id", id)))[0]["TokenVersion"]!;

    private Task<ApiWriteResponse> SetActiveAsync(int id, bool active) =>
        ApiClient.SendAsync(
            database, HttpMethod.Patch, $"/api/v1/admin/users/{id}", TestTokens.Sign(),
            new JsonObject { ["isActive"] = active }.ToJsonString(), $"prueba-rev-{Guid.NewGuid():N}");

    [Fact]
    public async Task Deactivating_an_account_stops_its_tokens_even_after_it_is_activated_again()
    {
        var id = await AccountAsync(role: 3);
        var token = Token("Administrator", id);
        (await StatusAsync(HttpMethod.Get, StaffRead, token)).ShouldBe(HttpStatusCode.OK);

        (await SetActiveAsync(id, false)).Status.ShouldBe(HttpStatusCode.OK);
        var deactivated = await StatusAsync(HttpMethod.Get, StaffRead, token);
        (await SetActiveAsync(id, true)).Status.ShouldBe(HttpStatusCode.OK);
        var reactivated = await StatusAsync(HttpMethod.Get, StaffRead, token);

        deactivated.ShouldBe(HttpStatusCode.Unauthorized);
        reactivated.ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(HttpMethod.Get, StaffRead, Token("Administrator", id, await VersionAsync(id)))).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Signing_out_stops_the_access_token_for_writes_but_not_the_reads_of_the_customer()
    {
        var session = await SessionAsync();
        (await StatusAsync(HttpMethod.Post, Write, session.Access)).ShouldBe(HttpStatusCode.BadRequest);

        var signOut = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/logout", cookie: $"refreshToken={session.Refresh}");

        signOut.Status.ShouldBe(HttpStatusCode.NoContent);
        var write = await ApiClient.SendAsync(database, HttpMethod.Post, Write, session.Access, "{}");
        write.Status.ShouldBe(HttpStatusCode.Unauthorized);
        write.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("TOKEN_INVALID");
        (await StatusAsync(HttpMethod.Get, CustomerRead, session.Access)).ShouldBe(HttpStatusCode.OK);
    }

    // Cerrar otra vez la misma sesión ya cerrada no vuelve a subir la versión: no dejaría en paz a las demás
    [Fact]
    public async Task Signing_out_twice_counts_once()
    {
        var session = await SessionAsync();
        var cookie = $"refreshToken={session.Refresh}";

        await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/logout", cookie: cookie);
        await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/logout", cookie: cookie);

        (await VersionAsync(session.Id)).ShouldBe(1);
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_stops_the_access_tokens()
    {
        var session = await SessionAsync();
        var cookie = $"refreshToken={session.Refresh}";
        var renewed = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/refresh", cookie: cookie);
        var access = renewed.Body!["accessToken"]!.GetValue<string>();

        var reused = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/refresh", cookie: cookie);

        reused.Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(HttpMethod.Post, Write, access)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_token_of_an_account_that_does_not_exist_is_refused_for_the_staff_and_for_writes()
    {
        (await StatusAsync(HttpMethod.Get, StaffRead, Token("Administrator", 999_999))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(HttpMethod.Post, Write, Token("Customer", 999_999))).ShouldBe(HttpStatusCode.Unauthorized);
    }
}
