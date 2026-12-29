// Nombres y contraseñas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El segundo factor del personal: la contraseña sola ya no abre sesión a un operador ni a un administrador. Recorre la activación, el
/// segundo paso del inicio de sesión, los códigos de recuperación y cada caso que debe negarse, sobre la base de datos real.
/// </summary>
[Trait("Category", "Database")]
public sealed class SecondFactorTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Password = "una-clave-larga";
    private const string LoginPath = "/api/v1/auth/login";
    private const string VerifyPath = "/api/v1/auth/second-factor/verify";
    private const string StartPath = "/api/v1/auth/second-factor/enrolment";
    private const string ConfirmPath = "/api/v1/auth/second-factor/enrolment/confirm";

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private static string Current(byte[] secret, int offset = 0) => Totp.Compute(secret, Totp.StepOf(DateTime.UtcNow) + offset);

    private async Task<(int Id, string Email)> NewAccountAsync(byte role = 3)
    {
        var email = $"personal-{Guid.NewGuid():N}@segundo-factor.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsActive)
            VALUES ({role}, N'{email}', N'{await Argon2idPasswordHasher.HashAsync(Password)}', N'Ana López', 1)
            """);
        return ((int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email)))[0]["IDUser"]!, email);
    }

    private Task<ApiWriteResponse> PostAsync(string path, JsonObject body, string? staffSecondFactor = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, path, json: body.ToJsonString(), staffSecondFactor: staffSecondFactor);

    private Task<ApiWriteResponse> SignInAsync(string email, string? staffSecondFactor = null) =>
        PostAsync(LoginPath, new JsonObject { ["email"] = email, ["password"] = Password }, staffSecondFactor);

    private Task<ApiWriteResponse> VerifyAsync(string challenge, string code) =>
        PostAsync(VerifyPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = code });

    private static string ChallengeOf(ApiWriteResponse reply) => reply.Body!["challengeToken"]!.GetValue<string>();

    /// <summary>Activa el factor de una cuenta como lo haría su dueño y devuelve el secreto, los códigos de recuperación y la respuesta.</summary>
    private async Task<(byte[] Secret, IReadOnlyList<string> RecoveryCodes, ApiWriteResponse Confirmed)> EnrolAsync(string email)
    {
        var challenge = ChallengeOf(await SignInAsync(email));
        var started = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });
        started.Status.ShouldBe(HttpStatusCode.OK);
        var secret = DecodeBase32(started.Body!["secret"]!.GetValue<string>());
        var confirmed = await PostAsync(ConfirmPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = Current(secret) });
        confirmed.Status.ShouldBe(HttpStatusCode.OK, confirmed.Body?.ToJsonString());
        return (secret, confirmed.Body!["recoveryCodes"]!.AsArray().Select(code => code!.GetValue<string>()).ToList(), confirmed);
    }

    private static byte[] DecodeBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>();
        var (buffer, bits) = (0, 0);
        foreach (var character in text)
        {
            buffer = (buffer << 5) | alphabet.IndexOf(character);
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }

        return [.. bytes];
    }

    private async Task<Dictionary<string, object?>> StateAsync(int id) =>
        (await database.QueryAsync("SELECT FailedAttempts, LockedUntil FROM dbo.Users WHERE IDUser = @id", ("@id", id)))[0];

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Staff_without_the_factor_gets_the_setup_step_and_no_session(byte role)
    {
        var (id, email) = await NewAccountAsync(role);

        var reply = await SignInAsync(email);

        reply.Status.ShouldBe(HttpStatusCode.Accepted);
        OpenApiContract.Load().Check("POST", LoginPath, 202, reply.Body).ShouldBeEmpty();
        reply.Body!["step"]!.GetValue<string>().ShouldBe("enrol");
        reply.Body["expiresIn"]!.GetValue<int>().ShouldBe(300);
        reply.Body.AsObject().ContainsKey("accessToken").ShouldBeFalse();
        (reply.SetCookies ?? []).ShouldBeEmpty();
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_customer_signs_in_with_the_password_alone()
    {
        var (_, email) = await NewAccountAsync(role: 1);

        var reply = await SignInAsync(email);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["accessToken"].ShouldNotBeNull();
    }

    [Fact]
    public async Task With_the_requirement_off_staff_without_the_factor_signs_in_with_the_password_alone()
    {
        var (_, email) = await NewAccountAsync();

        var reply = await SignInAsync(email, staffSecondFactor: "off");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["user"]!["role"]!.GetValue<string>().ShouldBe("Administrator");
    }

    [Fact]
    public async Task Setting_it_up_stores_the_secret_encrypted_and_opens_the_session_with_ten_recovery_codes()
    {
        var (id, email) = await NewAccountAsync();
        var challenge = ChallengeOf(await SignInAsync(email));

        var started = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });

        started.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", StartPath, 200, started.Body).ShouldBeEmpty();
        var secretText = started.Body!["secret"]!.GetValue<string>();
        secretText.ShouldMatch("^[A-Z2-7]{32}$");
        started.Body["provisioningUri"]!.GetValue<string>().ShouldStartWith("otpauth://totp/Luca%27s%20Bakery:");
        started.Body["provisioningUri"]!.GetValue<string>().ShouldContain($"secret={secretText}");

        var pending = (await database.QueryAsync("SELECT Secret, ConfirmedAt FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id))).ShouldHaveSingleItem();
        pending["ConfirmedAt"].ShouldBeNull();
        var stored = (byte[])pending["Secret"]!;
        stored.Length.ShouldBe(12 + 16 + Totp.SecretBytes);
        System.Text.Encoding.ASCII.GetString(stored).ShouldNotContain(secretText);
        // Todavía no hay sesión: un secreto sin confirmar no vale como segundo factor
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();

        var secret = DecodeBase32(secretText);
        var confirmed = await PostAsync(ConfirmPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = Current(secret) });

        confirmed.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", ConfirmPath, 200, confirmed.Body).ShouldBeEmpty();
        confirmed.SetCookies.ShouldNotBeNull().ShouldHaveSingleItem().ShouldStartWith("refreshToken=");
        confirmed.Body!["session"]!["user"]!["email"]!.GetValue<string>().ShouldBe(email);
        var codes = confirmed.Body["recoveryCodes"]!.AsArray();
        codes.Count.ShouldBe(10);
        codes.Select(code => code!.GetValue<string>()).Distinct().Count().ShouldBe(10);

        (await database.QueryAsync("SELECT ConfirmedAt FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id)))[0]["ConfirmedAt"].ShouldNotBeNull();
        var hashes = await database.QueryAsync("SELECT CodeHash, UsedAt FROM dbo.RecoveryCodes WHERE IDUser = @id", ("@id", id));
        hashes.Count.ShouldBe(10);
        hashes.ShouldAllBe(row => row["UsedAt"] == null && ((string)row["CodeHash"]!).Length == 64);
        hashes.Select(row => (string)row["CodeHash"]!).ShouldNotContain(code => codes.Any(shown => shown!.GetValue<string>() == code));
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldHaveSingleItem();
        var audit = (await database.QueryAsync(
            "SELECT IDUser, NewValue FROM dbo.AuditLog WHERE EntityName = N'UserSecondFactor' AND EntityKey = @key AND Action = N'Create'",
            ("@key", id.ToString(System.Globalization.CultureInfo.InvariantCulture)))).ShouldHaveSingleItem();
        audit["IDUser"].ShouldBe(id);
    }

    [Fact]
    public async Task Once_set_up_signing_in_asks_for_a_code_and_the_code_opens_the_session()
    {
        var (_, email) = await NewAccountAsync();
        var (secret, _, _) = await EnrolAsync(email);

        var challenged = await SignInAsync(email);
        var verified = await VerifyAsync(ChallengeOf(challenged), Current(secret, offset: 1));

        challenged.Status.ShouldBe(HttpStatusCode.Accepted);
        challenged.Body!["step"]!.GetValue<string>().ShouldBe("verify");
        (challenged.SetCookies ?? []).ShouldBeEmpty();
        verified.Status.ShouldBe(HttpStatusCode.OK, verified.Body?.ToJsonString());
        OpenApiContract.Load().Check("POST", VerifyPath, 200, verified.Body).ShouldBeEmpty();
        verified.SetCookies.ShouldNotBeNull().ShouldHaveSingleItem().ShouldStartWith("refreshToken=");
        verified.Body!["user"]!["email"]!.GetValue<string>().ShouldBe(email);
    }

    [Fact]
    public async Task An_account_that_set_it_up_still_needs_it_when_the_requirement_is_off()
    {
        var (_, email) = await NewAccountAsync();
        await EnrolAsync(email);

        var reply = await SignInAsync(email, staffSecondFactor: "off");

        reply.Status.ShouldBe(HttpStatusCode.Accepted);
        reply.Body!["step"]!.GetValue<string>().ShouldBe("verify");
    }

    [Fact]
    public async Task A_code_that_was_used_never_works_again()
    {
        var (_, email) = await NewAccountAsync();
        var (secret, _, _) = await EnrolAsync(email);
        var code = Current(secret, offset: 1);

        var first = await VerifyAsync(ChallengeOf(await SignInAsync(email)), code);
        var again = await VerifyAsync(ChallengeOf(await SignInAsync(email)), code);

        first.Status.ShouldBe(HttpStatusCode.OK);
        again.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(again).ShouldBe("SECOND_FACTOR_INVALID");
    }

    [Fact]
    public async Task The_code_used_to_confirm_the_setup_cannot_sign_in_either()
    {
        var (id, email) = await NewAccountAsync();
        var (secret, _, _) = await EnrolAsync(email);
        // El código de la confirmación, el del paso que quedó guardado: no depende de que el reloj cruce un paso entre dos llamadas
        var confirmStep = Convert.ToInt64((await database.QueryAsync("SELECT LastStep FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id)))[0]["LastStep"]!, System.Globalization.CultureInfo.InvariantCulture);

        var reply = await VerifyAsync(ChallengeOf(await SignInAsync(email)), Totp.Compute(secret, confirmStep));

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("SECOND_FACTOR_INVALID");
    }

    [Fact]
    public async Task A_wrong_code_counts_as_a_failed_attempt_and_five_of_them_lock_the_account()
    {
        var (id, email) = await NewAccountAsync();
        var (secret, _, _) = await EnrolAsync(email);
        var challenge = ChallengeOf(await SignInAsync(email));
        var wrong = Current(secret, offset: 5);

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var reply = await VerifyAsync(challenge, wrong);
            statuses.Add(reply.Status);
            Code(reply).ShouldBe("SECOND_FACTOR_INVALID");
        }

        statuses.ShouldAllBe(status => status == HttpStatusCode.Unauthorized);
        Convert.ToInt32((await StateAsync(id))["FailedAttempts"], System.Globalization.CultureInfo.InvariantCulture).ShouldBe(5);
        var locked = await VerifyAsync(challenge, Current(secret, offset: 1));
        locked.Status.ShouldBe((HttpStatusCode)423);
        Code(locked).ShouldBe("ACCOUNT_LOCKED");
    }

    [Fact]
    public async Task A_recovery_code_signs_in_once_whatever_the_case_or_the_hyphen()
    {
        var (_, email) = await NewAccountAsync();
        var (_, recovery, _) = await EnrolAsync(email);
        var typed = recovery[0].Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

        var first = await VerifyAsync(ChallengeOf(await SignInAsync(email)), typed);
        var again = await VerifyAsync(ChallengeOf(await SignInAsync(email)), recovery[0]);
        var other = await VerifyAsync(ChallengeOf(await SignInAsync(email)), recovery[1]);

        first.Status.ShouldBe(HttpStatusCode.OK);
        again.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(again).ShouldBe("SECOND_FACTOR_INVALID");
        other.Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_recovery_code_of_another_account_does_not_work()
    {
        var (_, mine) = await NewAccountAsync();
        var (_, theirs) = await NewAccountAsync();
        await EnrolAsync(mine);
        var (_, theirCodes, _) = await EnrolAsync(theirs);

        var reply = await VerifyAsync(ChallengeOf(await SignInAsync(mine)), theirCodes[0]);

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("SECOND_FACTOR_INVALID");
    }

    [Fact]
    public async Task A_confirmed_factor_is_never_replaced_by_someone_who_only_knows_the_password()
    {
        var (id, email) = await NewAccountAsync();
        await EnrolAsync(email);
        var before = (byte[])(await database.QueryAsync("SELECT Secret FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id)))[0]["Secret"]!;

        // Quien conoce la contraseña recibe el paso de verificar, pero aun con ese desafío no puede empezar otra activación
        var challenge = ChallengeOf(await SignInAsync(email));
        var reply = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });

        reply.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(reply).ShouldBe("SECOND_FACTOR_ALREADY_ENROLLED");
        ((byte[])(await database.QueryAsync("SELECT Secret FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id)))[0]["Secret"]!).ShouldBe(before);
    }

    [Fact]
    public async Task Starting_again_before_confirming_replaces_the_secret_that_was_never_confirmed()
    {
        var (id, email) = await NewAccountAsync();
        var challenge = ChallengeOf(await SignInAsync(email));

        var first = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });
        var second = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });
        var oldSecret = DecodeBase32(first.Body!["secret"]!.GetValue<string>());
        var stale = await PostAsync(ConfirmPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = Current(oldSecret) });

        second.Status.ShouldBe(HttpStatusCode.OK);
        second.Body!["secret"]!.GetValue<string>().ShouldNotBe(first.Body["secret"]!.GetValue<string>());
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id))).ShouldHaveSingleItem();
        stale.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(stale).ShouldBe("SECOND_FACTOR_INVALID");
    }

    [Fact]
    public async Task A_wrong_code_does_not_confirm_the_setup_and_gives_no_session_or_recovery_codes()
    {
        var (id, email) = await NewAccountAsync();
        var challenge = ChallengeOf(await SignInAsync(email));
        var started = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = challenge });
        var secret = DecodeBase32(started.Body!["secret"]!.GetValue<string>());

        var reply = await PostAsync(ConfirmPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = Current(secret, offset: 7) });

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        Code(reply).ShouldBe("SECOND_FACTOR_INVALID");
        (reply.SetCookies ?? []).ShouldBeEmpty();
        (await database.QueryAsync("SELECT ConfirmedAt FROM dbo.UserSecondFactors WHERE IDUser = @id", ("@id", id)))[0]["ConfirmedAt"].ShouldBeNull();
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RecoveryCodes WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.RefreshTokens WHERE IDUser = @id", ("@id", id))).ShouldBeEmpty();
        Convert.ToInt32((await StateAsync(id))["FailedAttempts"], System.Globalization.CultureInfo.InvariantCulture).ShouldBe(1);
    }

    [Fact]
    public async Task Confirming_without_having_started_and_verifying_without_a_factor_answer_a_conflict()
    {
        var (_, email) = await NewAccountAsync();
        var challenge = ChallengeOf(await SignInAsync(email));

        var confirm = await PostAsync(ConfirmPath, new JsonObject { ["challengeToken"] = challenge, ["code"] = "123456" });
        var verify = await VerifyAsync(challenge, "123456");

        confirm.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(confirm).ShouldBe("SECOND_FACTOR_NOT_STARTED");
        verify.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(verify).ShouldBe("SECOND_FACTOR_NOT_ENROLLED");
    }

    [Fact]
    public async Task A_challenge_that_is_forged_expired_or_from_another_key_is_refused_on_every_route()
    {
        var (id, _) = await NewAccountAsync();
        var keys = new SecondFactorKeys(Options.Create(new SecondFactorSettings { EncryptionKey = TestTokens.MfaKey }));
        var expired = keys.IssueChallenge(id, DateTime.UtcNow.AddMinutes(-10));
        var foreign = new SecondFactorKeys(Options.Create(new SecondFactorSettings { EncryptionKey = "another-key-of-more-than-twenty-four-characters" }))
            .IssueChallenge(id, DateTime.UtcNow);

        foreach (var challenge in new[] { expired, foreign, "not-a-challenge-at-all-0123456789" })
        {
            foreach (var path in new[] { StartPath, ConfirmPath, VerifyPath })
            {
                var reply = await PostAsync(path, new JsonObject { ["challengeToken"] = challenge, ["code"] = "123456" });
                reply.Status.ShouldBe(HttpStatusCode.Unauthorized, path);
                Code(reply).ShouldBe("CHALLENGE_INVALID");
            }
        }
    }

    [Fact]
    public async Task A_challenge_of_a_customer_or_of_a_disabled_account_does_not_work()
    {
        var (customer, _) = await NewAccountAsync(role: 1);
        var (staff, _) = await NewAccountAsync();
        await database.ExecuteAsync($"UPDATE dbo.Users SET IsActive = 0 WHERE IDUser = {staff}");
        var keys = new SecondFactorKeys(Options.Create(new SecondFactorSettings { EncryptionKey = TestTokens.MfaKey }));

        var forCustomer = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = keys.IssueChallenge(customer, DateTime.UtcNow) });
        var forDisabled = await PostAsync(StartPath, new JsonObject { ["challengeToken"] = keys.IssueChallenge(staff, DateTime.UtcNow) });

        forCustomer.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(forCustomer).ShouldBe("BUSINESS_RULE_VIOLATION");
        forDisabled.Status.ShouldBe(HttpStatusCode.Forbidden);
        Code(forDisabled).ShouldBe("ACCOUNT_DISABLED");
        (await database.QueryAsync("SELECT 1 AS X FROM dbo.UserSecondFactors WHERE IDUser IN (@customer, @staff)", ("@customer", customer), ("@staff", staff))).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_wrong_password_never_reaches_the_second_step()
    {
        var (_, email) = await NewAccountAsync();

        var reply = await PostAsync(LoginPath, new JsonObject { ["email"] = email, ["password"] = "otra-clave-larga" });

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        reply.Body!.AsObject().ContainsKey("challengeToken").ShouldBeFalse();
    }

    [Theory]
    [InlineData(VerifyPath)]
    [InlineData(StartPath)]
    [InlineData(ConfirmPath)]
    public async Task Rejects_a_body_that_does_not_have_what_the_route_needs(string path)
    {
        var reply = await ApiClient.SendAsync(database, HttpMethod.Post, path, json: "{}");
        var broken = await ApiClient.SendAsync(database, HttpMethod.Post, path, json: "{");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        broken.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Concurrent_uses_of_the_same_code_let_only_one_in()
    {
        var (_, email) = await NewAccountAsync();
        var (secret, _, _) = await EnrolAsync(email);
        var code = Current(secret, offset: 1);
        var challenges = new[] { ChallengeOf(await SignInAsync(email)), ChallengeOf(await SignInAsync(email)), ChallengeOf(await SignInAsync(email)) };

        var replies = await Task.WhenAll(challenges.Select(challenge => VerifyAsync(challenge, code)));

        replies.Count(reply => reply.Status == HttpStatusCode.OK).ShouldBe(1);
        replies.Count(reply => reply.Status == HttpStatusCode.Unauthorized).ShouldBe(2);
    }
}
