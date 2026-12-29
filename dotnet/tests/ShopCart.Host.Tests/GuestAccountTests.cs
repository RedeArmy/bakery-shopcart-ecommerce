// Nombres de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>POST /api/v1/auth/guest</c> y <c>PUT /api/v1/auth/guest/contact</c>: la cuenta de quien compra sin registrarse, que antes eran
/// <c>SP_Users_CreateGuest</c> y <c>SP_Users_SetGuestContact</c>.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class GuestAccountTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Start = "/api/v1/auth/guest";
    private const string Contact = "/api/v1/auth/guest/contact";

    [GeneratedRegex(@"^guest-[0-9a-f]{32}@guest\.invalid\z")]
    private static partial Regex PlaceholderEmail();

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string NewEmail() => $"invitado-{Guid.NewGuid():N}@contacto.test";

    private static string Hash(string token) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestTokens.Pepper), Encoding.UTF8.GetBytes(token)));

    private static string Token(int id, string role = "Customer") => TestTokens.Sign(role, id.ToString(CultureInfo.InvariantCulture));

    private Task<ApiWriteResponse> StartAsync(string? cookie = null) => ApiClient.SendAsync(database, HttpMethod.Post, Start, cookie: cookie);

    private Task<ApiWriteResponse> SaveAsync(string token, JsonObject body) =>
        ApiClient.SendAsync(database, HttpMethod.Put, Contact, token, body.ToJsonString());

    private static JsonObject Valid(string email) => new() { ["email"] = email, ["fullName"] = "  María Pérez  ", ["phone"] = " 5555-1234 " };

    private async Task<(int Id, string Token)> GuestAsync()
    {
        var reply = await StartAsync();
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return (reply.Body!["user"]!["idUser"]!.GetValue<int>(), reply.Body["accessToken"]!.GetValue<string>());
    }

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Users WHERE IDUser = @id", ("@id", id))).ShouldHaveSingleItem();

    private async Task<(int Id, string Email)> CustomerAsync()
    {
        var email = NewEmail();
        await database.ExecuteAsync($"INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'{email}', N'x', N'Ana López')");
        return ((int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!, email);
    }

    [Fact]
    public async Task Opens_a_guest_session_with_its_own_cookie_and_a_placeholder_account()
    {
        var reply = await StartAsync();

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Start, 201, reply.Body).ShouldBeEmpty();
        var user = reply.Body!["user"]!;
        user["isGuest"]!.GetValue<bool>().ShouldBeTrue();
        user["role"]!.GetValue<string>().ShouldBe("Customer");
        user["isActive"]!.GetValue<bool>().ShouldBeTrue();
        var refresh = reply.Body["refreshToken"]!.GetValue<string>();
        var cookie = reply.SetCookies.ShouldNotBeNull().ShouldHaveSingleItem();
        cookie.ShouldStartWith($"refreshToken={refresh};");
        cookie.ShouldContain("httponly");
        cookie.ShouldContain("path=/api/v1/auth");

        var row = await RowAsync(user["idUser"]!.GetValue<int>());
        row["IDRole"].ShouldBe((byte)1);
        row["IsGuest"].ShouldBe(true);
        row["PasswordHash"].ShouldBe("!");
        row["FullName"].ShouldBe("Invitado");
        PlaceholderEmail().IsMatch((string)row["Email"]!).ShouldBeTrue();
        user["email"]!.GetValue<string>().ShouldBe((string)row["Email"]!);
        var token = (await database.QueryAsync("SELECT TokenHash, RevokedAt FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", row["IDUser"]))).ShouldHaveSingleItem();
        token["TokenHash"].ShouldBe(Hash(refresh));
        token["RevokedAt"].ShouldBeNull();
    }

    // La cuenta queda como la dejaba SP_Users_CreateGuest, salvo el identificador y el correo inventado
    [Fact]
    public async Task Leaves_the_account_as_the_stored_procedure_did()
    {
        var (id, _) = await GuestAsync();
        await database.ExecuteAsync("DECLARE @id INT; EXEC dbo.SP_Users_CreateGuest @IDUser = @id OUTPUT;");
        var reference = (await database.QueryAsync(
            "SELECT TOP (1) * FROM dbo.Users WHERE IsGuest = 1 AND IDUser <> @id ORDER BY IDUser DESC", ("@id", id))).ShouldHaveSingleItem();
        var mine = await RowAsync(id);

        foreach (var column in new[] { "IDRole", "PasswordHash", "FullName", "Phone", "IsGuest", "IsActive", "FailedAttempts", "LockedUntil" })
        {
            mine[column].ShouldBe(reference[column], column);
        }
    }

    [Fact]
    public async Task The_guest_renews_its_session_but_can_never_sign_in_with_a_password()
    {
        var (id, access) = await GuestAsync();
        var started = await StartAsync();
        var renewed = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/refresh", cookie: $"refreshToken={started.Body!["refreshToken"]!.GetValue<string>()}");
        var profile = await ApiClient.GetAsync(database, "/api/v1/auth/me", access);
        var email = (string)(await RowAsync(id))["Email"]!;
        var login = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/login", json: new JsonObject { ["email"] = email, ["password"] = "!" }.ToJsonString());

        renewed.Status.ShouldBe(HttpStatusCode.OK);
        renewed.Body!["user"]!["isGuest"]!.GetValue<bool>().ShouldBeTrue();
        profile.Body!["isGuest"]!.GetValue<bool>().ShouldBeTrue();
        login.Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Allows_five_sessions_a_minute_and_then_answers_429()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var response = await client.PostAsync(Start, null, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(5).ShouldAllBe(status => status == HttpStatusCode.Created);
        statuses[5].ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Saves_the_contact_with_a_normalised_email_and_a_trimmed_name_and_phone()
    {
        var (id, token) = await GuestAsync();
        var email = NewEmail();

        var reply = await SaveAsync(token, Valid($"  {email.ToUpperInvariant()}  "));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", Contact, 200, reply.Body).ShouldBeEmpty();
        reply.Body!["idUser"]!.GetValue<int>().ShouldBe(id);
        reply.Body["email"]!.GetValue<string>().ShouldBe(email);
        reply.Body["fullName"]!.GetValue<string>().ShouldBe("María Pérez");
        reply.Body["phone"]!.GetValue<string>().ShouldBe("5555-1234");
        reply.Body["isGuest"]!.GetValue<bool>().ShouldBeTrue();
        var row = await RowAsync(id);
        row["Email"].ShouldBe(email);
        row["IsGuest"].ShouldBe(true);
        row["PasswordHash"].ShouldBe("!");
    }

    [Fact]
    public async Task Saves_a_null_phone_when_none_is_given_and_lets_a_guest_change_the_contact_again()
    {
        var (id, token) = await GuestAsync();
        await SaveAsync(token, Valid(NewEmail()));

        var email = NewEmail();
        var reply = await SaveAsync(token, new JsonObject { ["email"] = email, ["fullName"] = "Otra Persona" });

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await RowAsync(id))["Phone"].ShouldBeNull();
        (await RowAsync(id))["Email"].ShouldBe(email);
    }

    [Fact]
    public async Task Two_guests_can_give_the_same_contact_email()
    {
        var (_, first) = await GuestAsync();
        var (_, second) = await GuestAsync();
        var email = NewEmail();

        (await SaveAsync(first, Valid(email))).Status.ShouldBe(HttpStatusCode.OK);
        (await SaveAsync(second, Valid(email))).Status.ShouldBe(HttpStatusCode.OK);
    }

    // Aceptar el correo de una cuenta registrada dejaría a cualquiera hacerse pasar por su dueño
    [Fact]
    public async Task Refuses_the_email_of_a_registered_account_and_leaves_the_guest_untouched()
    {
        var (_, owner) = await CustomerAsync();
        var (id, token) = await GuestAsync();
        var before = await RowAsync(id);

        var reply = await SaveAsync(token, Valid(owner));

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(reply).ShouldBe("EMAIL_BELONGS_TO_ACCOUNT");
        OpenApiContract.Load().Check("PUT", Contact, 409, reply.Body).ShouldBeEmpty();
        (await RowAsync(id))["Email"].ShouldBe(before["Email"]);
        (await RowAsync(id))["FullName"].ShouldBe("Invitado");
    }

    // Mismo resultado que SP_Users_SetGuestContact con las mismas entradas
    [Fact]
    public async Task Gives_the_same_outcome_as_the_stored_procedure()
    {
        var (_, owner) = await CustomerAsync();
        var (id, token) = await GuestAsync();
        await database.ExecuteAsync("DECLARE @id INT; EXEC dbo.SP_Users_CreateGuest @IDUser = @id OUTPUT; SELECT @id;");
        var reference = (int)(await database.QueryAsync("SELECT TOP (1) IDUser FROM dbo.Users WHERE IsGuest = 1 ORDER BY IDUser DESC"))[0]["IDUser"]!;
        var email = NewEmail();

        (await SaveAsync(token, Valid(email))).Status.ShouldBe(HttpStatusCode.OK);
        await database.ExecuteAsync($"EXEC dbo.SP_Users_SetGuestContact @IDUser = {reference}, @Email = N'{email}', @FullName = N'María Pérez', @Phone = N'5555-1234'");
        var (mine, theirs) = (await RowAsync(id), await RowAsync(reference));
        foreach (var column in new[] { "Email", "FullName", "Phone", "IDRole", "IsGuest", "PasswordHash" })
        {
            mine[column].ShouldBe(theirs[column], column);
        }

        var (_, otherToken) = await GuestAsync();
        (await SaveAsync(otherToken, Valid(owner))).Status.ShouldBe(HttpStatusCode.Conflict);
        var failure = await Should.ThrowAsync<Exception>(() => database.ExecuteAsync(
            $"EXEC dbo.SP_Users_SetGuestContact @IDUser = {reference}, @Email = N'{owner}', @FullName = N'X'"));
        failure.Message.ShouldContain("EMAIL_BELONGS_TO_ACCOUNT");
    }

    [Theory]
    [InlineData("""{"email":"no-es-un-correo","fullName":"María"}""", "email")]
    [InlineData("""{"email":"x@guest.invalid","fullName":"María"}""", "email")]
    [InlineData("""{"email":"a@contacto.test","fullName":"   "}""", "fullName")]
    [InlineData("""{"email":"a@contacto.test","fullName":"María","phone":"abc"}""", "phone")]
    [InlineData("""{"fullName":"María"}""", "email")]
    public async Task Refuses_a_contact_that_is_not_valid_and_changes_nothing(string json, string field)
    {
        var (id, token) = await GuestAsync();
        var before = await RowAsync(id);

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, Contact, token, json);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
        (await RowAsync(id))["Email"].ShouldBe(before["Email"]);
    }

    [Fact]
    public async Task Refuses_a_body_that_is_not_json()
    {
        var (_, token) = await GuestAsync();

        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, Contact, token, "{");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_JSON");
    }

    [Fact]
    public async Task Asks_for_a_token()
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Put, Contact, json: Valid(NewEmail()).ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // Quien ya tiene cuenta no tiene datos de contacto de invitado: cambiarle el correo sería tomar la cuenta
    [Theory]
    [InlineData("Customer")]
    [InlineData("Operator")]
    [InlineData("Administrator")]
    public async Task Refuses_an_account_that_is_not_a_guest_and_leaves_it_untouched(string role)
    {
        var email = NewEmail();
        var roleId = role switch { "Customer" => 1, "Operator" => 2, _ => 3 };
        await database.ExecuteAsync($"INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES ({roleId}, N'{email}', N'x', N'Personal')");
        var id = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!;

        var reply = await SaveAsync(Token(id, role), Valid(NewEmail()));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("BUSINESS_RULE_VIOLATION");
        (await RowAsync(id))["Email"].ShouldBe(email);
    }

    [Fact]
    public async Task Refuses_the_token_of_an_account_that_does_not_exist()
    {
        var reply = await SaveAsync(Token(2_000_000_000), Valid(NewEmail()));

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("TOKEN_INVALID");
    }

    // V0036: la cuenta de la aplicación entra por una vista que solo admite invitados
    [Theory]
    [InlineData("INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (3, N'{0}', N'!', N'Intruso', 1)")]
    [InlineData("INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'{0}', N'!', N'Intruso', 0)")]
    [InlineData("INSERT INTO dbo.VW_Guest_Accounts (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'{0}', N'$argon2id$v=19$m=19456,t=2,p=1$x$y', N'Intruso', 1)")]
    [InlineData("INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'{0}', N'!', N'Intruso', 1)")]
    public async Task The_application_account_cannot_create_anything_but_a_guest(string statement)
    {
        var email = NewEmail();

        (await database.AsApplicationAsync(string.Format(CultureInfo.InvariantCulture, statement, email))).ShouldNotBeNull();

        (await database.QueryAsync("SELECT 1 FROM dbo.Users WHERE Email = @email", ("@email", email))).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_application_account_cannot_change_the_email_of_a_registered_account_through_the_view()
    {
        var (id, email) = await CustomerAsync();

        // La vista solo ve invitados: la sentencia no encuentra la fila y no cambia nada
        (await database.AsApplicationAsync($"UPDATE dbo.VW_Guest_Accounts SET Email = N'{NewEmail()}' WHERE IDUser = {id}")).ShouldBeNull();

        (await RowAsync(id))["Email"].ShouldBe(email);
    }

    [Theory]
    [InlineData("UPDATE dbo.VW_Guest_Accounts SET IDRole = 3")]
    [InlineData("UPDATE dbo.VW_Guest_Accounts SET PasswordHash = N'x'")]
    [InlineData("UPDATE dbo.VW_Guest_Accounts SET IsGuest = 0")]
    [InlineData("UPDATE dbo.Users SET Email = N'tomada@contacto.test'")]
    [InlineData("DELETE FROM dbo.VW_Guest_Accounts")]
    public async Task The_application_account_cannot_turn_a_guest_into_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
