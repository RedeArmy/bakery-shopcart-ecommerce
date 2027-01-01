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
/// <c>POST /api/v1/auth/login</c> y <c>GET /api/v1/auth/me</c>: el inicio de sesión que antes servía Express con los procedimientos
/// <c>SP_Users_*</c> y <c>SP_Tokens_*</c>. Responde y deja la base como ellos, con los mismos códigos de error.
/// </summary>
[Trait("Category", "Database")]
public sealed class SignInTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Path = "/api/v1/auth/login";
    private const string Password = "una-clave-larga";

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string Body(string email, string password = Password) =>
        new JsonObject { ["email"] = email, ["password"] = password }.ToJsonString();

    private Task<ApiWriteResponse> SignInAsync(string email, string password = Password, string? staffSecondFactor = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, json: Body(email, password), staffSecondFactor: staffSecondFactor);

    /// <summary>Una cuenta con contraseña conocida, del rol dado; el hash lo calcula el mismo código que lo verifica.</summary>
    private async Task<(int Id, string Email)> NewAccountAsync(byte role = 1, bool active = true, string password = Password)
    {
        var email = $"sesion-{Guid.NewGuid():N}@sesiones.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsActive)
            VALUES ({role}, N'{email}', N'{await Argon2idPasswordHasher.HashAsync(password)}', N'Ana López', {(active ? 1 : 0)})
            """);
        return ((int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!, email);
    }

    private async Task<Dictionary<string, object?>> StateAsync(int id) =>
        (await database.QueryAsync(
            "SELECT FailedAttempts, LockedUntil, DATEDIFF(SECOND, SYSUTCDATETIME(), LockedUntil) AS LockSeconds FROM dbo.Users WHERE IDUser = @id",
            ("@id", id)))[0];

    private static string TokenHash(string token) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestTokens.Pepper), Encoding.UTF8.GetBytes(token)));

    // Un hash de @node-rs/argon2, que es quien guardó las contraseñas hasta ahora: con sal 0123456789abcdef
    [Theory]
    [InlineData("correct horse battery", "69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4", true)]
    [InlineData("contraseña-ñandú 🍰", "iPlHtcXsxHt0T/w4L7q3y7aTo7CWx+e46PyCnZ9LkLw", true)]
    [InlineData("correct horse batterz", "69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4", false)]
    public async Task Verifies_the_hashes_that_the_express_backend_stored(string password, string hash, bool matches) =>
        (await Argon2idPasswordHasher.VerifyAsync($"$argon2id$v=19$m=19456,t=2,p=1$MDEyMzQ1Njc4OWFiY2RlZg${hash}", password)).ShouldBe(matches);

    [Theory]
    [InlineData("")]
    [InlineData("!")]
    [InlineData("plain text")]
    [InlineData("$argon2i$v=19$m=19456,t=2,p=1$MDEyMzQ1Njc4OWFiY2RlZg$69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    [InlineData("$argon2id$v=19$m=999999999,t=2,p=1$MDEyMzQ1Njc4OWFiY2RlZg$69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$%%%$69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=2$MDEyMzQ1Njc4OWFiY2RlZg$69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    [InlineData("$argon2id$v=19$m=19456,t=2,p=1$MDEyMzQ1Njc$69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    public async Task A_hash_that_is_not_one_never_lets_anyone_in(string hash) =>
        (await Argon2idPasswordHasher.VerifyAsync(hash, "correct horse battery")).ShouldBeFalse();

    [Fact]
    public async Task Signs_in_and_answers_what_the_contract_says()
    {
        var (id, email) = await NewAccountAsync(role: 2);

        // Con el segundo factor del personal apagado el operador entra con la contraseña sola (con él encendido lo prueba SecondFactorTests)
        var reply = await SignInAsync($"  {email.ToUpperInvariant()}  ", staffSecondFactor: "off");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", Path, 200, reply.Body).ShouldBeEmpty();
        var user = reply.Body!["user"]!;
        user["idUser"]!.GetValue<int>().ShouldBe(id);
        user["role"]!.GetValue<string>().ShouldBe("Operator");
        user["email"]!.GetValue<string>().ShouldBe(email);
        user["fullName"]!.GetValue<string>().ShouldBe("Ana López");
        user["isActive"]!.GetValue<bool>().ShouldBeTrue();
        user["isGuest"]!.GetValue<bool>().ShouldBeFalse();
        reply.Body["expiresIn"]!.GetValue<int>().ShouldBe(900);
        reply.Body.AsObject().ContainsKey("passwordHash").ShouldBeFalse();
    }

    [Fact]
    public async Task The_access_token_is_the_one_that_every_route_accepts()
    {
        var (_, email) = await NewAccountAsync();
        var signedIn = await SignInAsync(email);

        var profile = await ApiClient.GetAsync(database, "/api/v1/auth/me", signedIn.Body!["accessToken"]!.GetValue<string>());

        profile.Status.ShouldBe(HttpStatusCode.OK);
        profile.Body!["email"]!.GetValue<string>().ShouldBe(email);
        var token = signedIn.Body["accessToken"]!.GetValue<string>().Split('.');
        Encoding.UTF8.GetString(Convert.FromBase64String(token[0] + new string('=', (4 - (token[0].Length % 4)) % 4))).ShouldBe("""{"alg":"HS256","kid":"NQUg8MPh"}""");
    }

    [Fact]
    public async Task Sets_the_refresh_cookie_and_keeps_only_its_hash()
    {
        var (id, email) = await NewAccountAsync();

        var reply = await SignInAsync(email);

        var refresh = reply.Body!["refreshToken"]!.GetValue<string>();
        refresh.Length.ShouldBe(64);
        var cookie = reply.SetCookies.ShouldNotBeNull().ShouldHaveSingleItem();
        cookie.ShouldStartWith($"refreshToken={refresh};");
        cookie.ShouldContain("httponly");
        cookie.ShouldContain("samesite=strict");
        cookie.ShouldContain("path=/api/v1/auth");
        cookie.ShouldContain("max-age=604800");
        cookie.ShouldNotContain("secure");

        var stored = (await database.QueryAsync("SELECT TokenHash, RevokedAt, ExpiresAt FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldHaveSingleItem();
        stored["TokenHash"].ShouldBe(TokenHash(refresh));
        stored["RevokedAt"].ShouldBeNull();
        ((DateTime)stored["ExpiresAt"]! - DateTime.UtcNow).TotalDays.ShouldBeInRange(6.9, 7.1);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_answer_the_same()
    {
        var (_, email) = await NewAccountAsync();

        var wrongPassword = await SignInAsync(email, "otra-clave-larga");
        var unknown = await SignInAsync($"nadie-{Guid.NewGuid():N}@sesiones.test");

        wrongPassword.Status.ShouldBe(HttpStatusCode.Unauthorized);
        unknown.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(wrongPassword).ShouldBe("INVALID_CREDENTIALS");
        wrongPassword.Body!["error"]!["message"]!.ToJsonString().ShouldBe(unknown.Body!["error"]!["message"]!.ToJsonString());
        wrongPassword.SetCookies.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_guest_account_never_signs_in()
    {
        var email = $"guest-{Guid.NewGuid():N}@guest.invalid";
        await database.ExecuteAsync($"INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'{email}', N'!', N'Invitado', 1)");

        var reply = await SignInAsync(email, "!");

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task A_disabled_account_with_the_right_password_is_refused_and_one_with_a_wrong_password_just_fails()
    {
        var (id, email) = await NewAccountAsync(active: false);

        var right = await SignInAsync(email);
        var wrong = await SignInAsync(email, "otra-clave-larga");

        right.Status.ShouldBe(HttpStatusCode.Forbidden);
        Code(right).ShouldBe("ACCOUNT_DISABLED");
        wrong.Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();
    }

    // Los intentos fallidos siguen la misma cuenta que SP_Users_RecordFailedAttempt: 1, 2, 4, 8, 16, 32 y 60 minutos desde el 5.º
    [Fact]
    public async Task Locks_the_account_progressively_like_the_stored_procedure_does()
    {
        var (mine, myEmail) = await NewAccountAsync();
        var (theirs, theirEmail) = await NewAccountAsync();

        for (var attempt = 1; attempt <= 13; attempt++)
        {
            var reply = await SignInAsync(myEmail, "otra-clave-larga");
            await database.ExecuteAsync($"EXEC dbo.SP_Users_RecordFailedAttempt @Email = N'{theirEmail}'");

            reply.Status.ShouldBe(HttpStatusCode.Unauthorized, $"attempt {attempt}");
            var (a, b) = (await StateAsync(mine), await StateAsync(theirs));
            a["FailedAttempts"].ShouldBe(b["FailedAttempts"], $"attempt {attempt}");
            (a["LockedUntil"] is null).ShouldBe(b["LockedUntil"] is null, $"attempt {attempt}");
            if (a["LockSeconds"] is int lockedA)
            {
                Math.Abs(lockedA - (int)b["LockSeconds"]!).ShouldBeLessThan(10, $"attempt {attempt}");
            }

            // Para seguir probando sin esperar, se levanta el bloqueo de las dos cuentas y se conserva el contador
            await database.ExecuteAsync($"UPDATE dbo.Users SET LockedUntil = NULL WHERE IDUser IN ({mine}, {theirs})");
        }

        Convert.ToInt32((await StateAsync(mine))["FailedAttempts"], CultureInfo.InvariantCulture).ShouldBe(13);
    }

    [Fact]
    public async Task A_locked_account_says_until_when_and_does_not_try_the_password()
    {
        var (id, email) = await NewAccountAsync();
        await database.ExecuteAsync($"UPDATE dbo.Users SET FailedAttempts = 5, LockedUntil = DATEADD(MINUTE, 10, SYSUTCDATETIME()) WHERE IDUser = {id}");

        var rightPassword = await SignInAsync(email);
        var wrongPassword = await SignInAsync(email, "otra-clave-larga");

        foreach (var reply in new[] { rightPassword, wrongPassword })
        {
            reply.Status.ShouldBe(HttpStatusCode.Locked);
            Code(reply).ShouldBe("ACCOUNT_LOCKED");
            OpenApiContract.Load().Check("POST", Path, 423, reply.Body).ShouldBeEmpty();
            DateTime.Parse(reply.Body!["error"]!["details"]!["lockedUntil"]!.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal)
                .ShouldBeGreaterThan(DateTime.UtcNow.AddMinutes(8));
        }

        Convert.ToInt32((await StateAsync(id))["FailedAttempts"], CultureInfo.InvariantCulture).ShouldBe(5);
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_lock_that_has_expired_lets_the_right_password_in_and_clears_the_counter()
    {
        var (id, email) = await NewAccountAsync();
        await database.ExecuteAsync($"UPDATE dbo.Users SET FailedAttempts = 6, LockedUntil = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE IDUser = {id}");

        var reply = await SignInAsync(email);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var state = await StateAsync(id);
        state["FailedAttempts"].ShouldBe(0);
        state["LockedUntil"].ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"password":"x"}""", "email")]
    [InlineData("""{"email":"no-es-un-correo","password":"x"}""", "email")]
    [InlineData("""{"email":"   ","password":"x"}""", "email")]
    [InlineData("""{"email":"ana@sesiones.test"}""", "password")]
    [InlineData("""{"email":"ana@sesiones.test","password":""}""", "password")]
    [InlineData("""{"email":"ana@sesiones.test","password":7}""", "password")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, Path, json: body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
    }

    [Fact]
    public async Task Refuses_a_body_that_is_not_json()
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, Path, json: "{");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_JSON");
    }

    [Fact]
    public async Task Allows_five_attempts_a_minute_and_then_answers_429()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var content = new StringContent(Body($"nadie-{attempt}@sesiones.test"), Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(Path, content, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(5).ShouldAllBe(status => status == HttpStatusCode.Unauthorized);
        statuses[5].ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData(1, "Customer")]
    [InlineData(2, "Operator")]
    [InlineData(3, "Administrator")]
    public async Task Answers_the_profile_of_whoever_carries_the_token(byte role, string name)
    {
        var (id, email) = await NewAccountAsync(role);

        var reply = await ApiClient.GetAsync(database, "/api/v1/auth/me", TestTokens.Sign(name, id.ToString(CultureInfo.InvariantCulture)));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("GET", "/api/v1/auth/me", 200, reply.Body).ShouldBeEmpty();
        reply.Body!["role"]!.GetValue<string>().ShouldBe(name);
        reply.Body["email"]!.GetValue<string>().ShouldBe(email);
        reply.Body.AsObject().ContainsKey("passwordHash").ShouldBeFalse();
    }

    [Fact]
    public async Task The_profile_of_an_account_that_no_longer_exists_is_a_404_and_without_a_token_a_401()
    {
        var gone = await ApiClient.GetAsync(database, "/api/v1/auth/me", TestTokens.Sign("Customer", "99999999"));
        var anonymous = await ApiClient.GetAsync(database, "/api/v1/auth/me");

        gone.Status.ShouldBe(HttpStatusCode.NotFound);
        gone.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("NOT_FOUND");
        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("SELECT PasswordHash, FailedAttempts FROM dbo.Users")]
    // Recuperar y cambiar la contraseña (TD-42, V0081)
    [InlineData("UPDATE dbo.Users SET PasswordHash = N'x', EmailVerifiedAt = NULL WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET FailedAttempts = FailedAttempts + 1, LockedUntil = NULL WHERE IDUser = 0")]
    [InlineData("SELECT IDRefreshToken, IDUser, IDFamily, TokenHash, ExpiresAt, RevokedAt, IDReplacedBy FROM dbo.RefreshTokens")]
    [InlineData("INSERT dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt) SELECT 0, NEWID(), REPLICATE('a', 64), SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET RevokedAt = SYSUTCDATETIME(), IDReplacedBy = 0 WHERE IDRefreshToken = 0")]
    public async Task The_application_account_can_do_what_signing_in_needs(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("UPDATE dbo.Users SET IDRole = 3 WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.Users SET Email = Email WHERE IDUser = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET TokenHash = TokenHash WHERE IDRefreshToken = 0")]
    [InlineData("UPDATE dbo.RefreshTokens SET ExpiresAt = ExpiresAt WHERE IDRefreshToken = 0")]
    [InlineData("INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'root@x.test', N'x', N'Root')")]
    public async Task The_application_account_still_cannot_change_who_an_account_is(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
