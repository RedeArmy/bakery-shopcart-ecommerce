// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Recuperar y cambiar la contraseña y verificar el correo (TD-42), leyendo el enlace del correo que sale.</summary>
[Trait("Category", "Database")]
public sealed partial class AccountRecoveryTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Auth = "/api/v1/auth";
    private const string Old = "clave-inicial-larga-1";
    private const string New = "clave-nueva-larga-2";

    [GeneratedRegex("token=([0-9a-f]{64})")]
    private static partial Regex Link();

    [Fact]
    public async Task The_link_of_the_mail_sets_a_new_password_once()
    {
        var email = await RegisterAsync();
        var session = await SignInAsync(email, Old);
        await DeliverAsync();

        var asked = await PostAsync("/password/forgot", new JsonObject { ["email"] = email });
        var again = await PostAsync("/password/forgot", new JsonObject { ["email"] = email });
        var unknown = await PostAsync("/password/forgot", new JsonObject { ["email"] = "nadie@cuentas.test" });
        var mail = (await DeliverAsync()).ShouldHaveSingleItem();
        var token = Link().Match(mail).Groups[1].Value;
        var reset = await PostAsync("/password/reset", new JsonObject { ["token"] = token, ["password"] = New });
        var twice = await PostAsync("/password/reset", new JsonObject { ["token"] = token, ["password"] = New });

        new[] { asked.Status, again.Status, unknown.Status }.ShouldAllBe(status => status == HttpStatusCode.Accepted);
        reset.Status.ShouldBe(HttpStatusCode.NoContent);
        twice.Status.ShouldBe(HttpStatusCode.BadRequest);
        OpenApiContract.Load().Check("POST", Auth + "/password/reset", 400, twice.Body).ShouldBeEmpty();
        // Las sesiones abiertas se cierran y la contraseña vieja deja de servir
        (await PostAsync("/refresh", new JsonObject { ["refreshToken"] = session["refreshToken"]!.GetValue<string>() })).Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await PostAsync("/login", Credentials(email, Old))).Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await SignInAsync(email, New))["user"]!["emailVerified"]!.GetValue<bool>().ShouldBeTrue();
        (await DeliverAsync()).ShouldHaveSingleItem().ShouldContain(email);
    }

    [Fact]
    public async Task Registering_sends_a_link_that_confirms_the_address()
    {
        await DeliverAsync();
        var email = await RegisterAsync();
        var token = Link().Match((await DeliverAsync()).ShouldHaveSingleItem()).Groups[1].Value;

        var verified = await PostAsync("/email/verify", new JsonObject { ["token"] = token });
        var asReset = await PostAsync("/password/reset", new JsonObject { ["token"] = token, ["password"] = New });

        verified.Status.ShouldBe(HttpStatusCode.NoContent);
        asReset.Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SignInAsync(email, Old))["user"]!["emailVerified"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task Changing_the_password_needs_the_current_one_and_keeps_only_the_new_session()
    {
        var email = await RegisterAsync();
        var session = await SignInAsync(email, Old);
        var access = session["accessToken"]!.GetValue<string>();

        var wrong = await PostAsync("/password/change", Change("otra-cosa-larga", New), access);
        var changed = await PostAsync("/password/change", Change(Old, New), access);

        wrong.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        changed.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", Auth + "/password/change", 200, changed.Body).ShouldBeEmpty();
        (await PostAsync("/refresh", new JsonObject { ["refreshToken"] = session["refreshToken"]!.GetValue<string>() })).Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await PostAsync("/refresh", new JsonObject { ["refreshToken"] = changed.Body!["refreshToken"]!.GetValue<string>() })).Status.ShouldBe(HttpStatusCode.OK);
        (await PostAsync("/login", Credentials(email, New))).Status.ShouldBe(HttpStatusCode.OK);
    }

    private static JsonObject Credentials(string email, string password) => new() { ["email"] = email, ["password"] = password };

    private static JsonObject Change(string current, string next) => new() { ["currentPassword"] = current, ["newPassword"] = next };

    private Task<ApiWriteResponse> PostAsync(string path, JsonObject body, string? token = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, Auth + path, token, body.ToJsonString());

    private async Task<string> RegisterAsync()
    {
        var email = $"{Guid.NewGuid():N}@cuentas.test";
        var created = await PostAsync("/register", new JsonObject { ["email"] = email, ["password"] = Old, ["fullName"] = "Ana", ["termsVersion"] = ShopCart.SharedKernel.Policies.Version });
        created.Status.ShouldBe(HttpStatusCode.Created);
        return email;
    }

    private async Task<JsonNode> SignInAsync(string email, string password)
    {
        var reply = await PostAsync("/login", Credentials(email, password));
        reply.Status.ShouldBe(HttpStatusCode.OK);
        return reply.Body!;
    }

    // Los cuerpos de lo que sale ahora, ya sin la codificación del correo
    private async Task<List<string>> DeliverAsync()
    {
        var folder = Directory.CreateTempSubdirectory("shopcart-mail-");
        await database.DeliverAsync(folder.FullName);
        var mails = folder.GetFiles().Select(file => Decode(File.ReadAllText(file.FullName))).ToList();
        folder.Delete(recursive: true);
        return mails;
    }

    private static string Decode(string message)
    {
        var start = message.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var headers = message[..start];
        var body = message[(start + 4)..];
        return headers + "\n" + (headers.Contains("base64", StringComparison.OrdinalIgnoreCase)
            ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(body.Replace("\r\n", string.Empty, StringComparison.Ordinal)))
            : body.Replace("=\r\n", string.Empty, StringComparison.Ordinal).Replace("=3D", "=", StringComparison.Ordinal));
    }
}
