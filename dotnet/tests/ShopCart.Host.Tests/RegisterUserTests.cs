// Nombres y contraseñas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>POST /api/v1/auth/register</c>: el alta de una cuenta de cliente. Deja la fila como <c>SP_Users_Register</c> y guarda un hash
/// que el inicio de sesión de Express puede verificar.
/// </summary>
[Trait("Category", "Database")]
public sealed class RegisterUserTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Path = "/api/v1/auth/register";
    private const string Password = "una-clave-larga";

    private static string NewEmail() => $"alta-{Guid.NewGuid():N}@registro.test";

    private static JsonObject Valid(string email) => new()
    {
        ["email"] = email,
        ["password"] = Password,
        ["fullName"] = "  Ana López  ",
        ["termsVersion"] = ShopCart.SharedKernel.Policies.Version,
    };

    private Task<ApiWriteResponse> RegisterAsync(string body) => ApiClient.SendAsync(database, HttpMethod.Post, Path, json: body);

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private Task<IReadOnlyList<Dictionary<string, object?>>> RowsAsync(string email) =>
        database.QueryAsync("SELECT * FROM dbo.Users WHERE Email = @email ORDER BY IDUser", ("@email", email));

    // Valores calculados con @node-rs/argon2, que es quien verifica la contraseña al iniciar sesión
    [Theory]
    [InlineData("correct horse battery", "69I7qCjDTsQwhQqFvpQJiqEI0lGQvxC84fXE0Ktxca4")]
    [InlineData("contraseña-ñandú 🍰", "iPlHtcXsxHt0T/w4L7q3y7aTo7CWx+e46PyCnZ9LkLw")]
    public async Task Hashes_the_password_as_the_express_backend_does(string password, string hash) =>
        (await Argon2idPasswordHasher.HashAsync(password, Encoding.ASCII.GetBytes("0123456789abcdef")))
            .ShouldBe($"$argon2id$v=19$m=19456,t=2,p=1$MDEyMzQ1Njc4OWFiY2RlZg${hash}");

    [Fact]
    public async Task Creates_an_active_customer_account_with_the_normalised_email()
    {
        var email = NewEmail();
        var body = Valid($"  {email.ToUpperInvariant()}  ");
        body["idRole"] = 3;
        body["role"] = "Administrator";

        var reply = await RegisterAsync(body.ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.Created);
        var row = (await RowsAsync(email)).ShouldHaveSingleItem();
        reply.Body!["idUser"]!.GetValue<int>().ShouldBe((int)row["IDUser"]!);
        row["IDRole"].ShouldBe((byte)1);
        row["Email"].ShouldBe(email);
        row["FullName"].ShouldBe("Ana López");
        row["Phone"].ShouldBeNull();
        row["IsActive"].ShouldBe(true);
        row["IsGuest"].ShouldBe(false);
        ((string)row["PasswordHash"]!).ShouldStartWith("$argon2id$v=19$m=19456,t=2,p=1$");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2020-01-01")]
    public async Task Registering_without_accepting_the_current_terms_is_refused(string? version)
    {
        var email = NewEmail();
        var body = Valid(email);
        body["termsVersion"] = version;

        var reply = await RegisterAsync(body.ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        Code(reply).ShouldBe("TERMS_NOT_ACCEPTED");
        (await RowsAsync(email)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_accepted_version_is_kept_with_the_account()
    {
        var email = NewEmail();

        var reply = await RegisterAsync(Valid(email).ToJsonString());

        var user = reply.Body!["idUser"]!.GetValue<int>();
        var row = (await database.QueryAsync($"SELECT * FROM dbo.PolicyAcceptances WHERE IDUser = {user}")).ShouldHaveSingleItem();
        row["Version"].ShouldBe(ShopCart.SharedKernel.Policies.Version);
        row["IDOrder"].ShouldBeNull();
        (await database.AsApplicationAsync($"DELETE FROM dbo.PolicyAcceptances WHERE IDUser = {user}")).ShouldNotBeNull();
    }

    // V0033: el INSERT sobre la tabla se retiró y la vista solo admite clientes, así que la base rechaza lo que el código nunca envía
    [Theory]
    [InlineData("INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'{0}', N'x', N'Intruso')")]
    [InlineData("INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'{0}', N'x', N'Intruso')")]
    [InlineData("INSERT INTO dbo.VW_Customer_Registrations (IDRole, Email, PasswordHash, FullName) VALUES (3, N'{0}', N'x', N'Intruso')")]
    [InlineData("INSERT INTO dbo.VW_Customer_Registrations (IDRole, Email, PasswordHash, FullName) VALUES (2, N'{0}', N'x', N'Intruso')")]
    public async Task The_application_account_cannot_create_anything_but_a_customer_through_the_registration_view(string statement)
    {
        var email = NewEmail();

        (await database.AsApplicationAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, statement, email))).ShouldNotBeNull();

        (await RowsAsync(email)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_application_account_can_create_a_customer_through_the_registration_view_and_read_its_identifier()
    {
        var email = NewEmail();

        (await database.AsApplicationAsync(
            $"INSERT INTO dbo.VW_Customer_Registrations (IDRole, Email, PasswordHash, FullName) OUTPUT INSERTED.IDUser VALUES (1, N'{email}', N'x', N'Cliente')"))
            .ShouldBeNull();

        (await RowsAsync(email)).ShouldHaveSingleItem()["IDRole"].ShouldBe((byte)1);
    }

    [Fact]
    public async Task Refuses_the_email_of_an_account_whatever_its_case()
    {
        var email = NewEmail();
        (await RegisterAsync(Valid(email).ToJsonString())).Status.ShouldBe(HttpStatusCode.Created);

        var again = await RegisterAsync(Valid(email.ToUpperInvariant()).ToJsonString());

        again.Status.ShouldBe(HttpStatusCode.Conflict);
        Code(again).ShouldBe("EMAIL_ALREADY_REGISTERED");
        (await RowsAsync(email)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task Lets_somebody_who_bought_as_a_guest_register_with_the_same_email()
    {
        var email = NewEmail();
        await database.ExecuteAsync($"INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'{email}', N'x', N'Invitado', 1);");

        var reply = await RegisterAsync(Valid(email).ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await RowsAsync(email)).Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("email", "\"sin-arroba\"")]
    [InlineData("email", "\"a..b@registro.test\"")]
    [InlineData("email", "null")]
    [InlineData("password", "\"corta\"")]
    [InlineData("password", "1234567890")]
    [InlineData("fullName", "\"   \"")]
    [InlineData("phone", "\"\"")]
    [InlineData("phone", "\"abc\"")]
    [InlineData("phone", "55550000")]
    public async Task Rejects_what_the_contract_does_not_accept(string field, string json)
    {
        var body = Valid(NewEmail());
        body[field] = JsonNode.Parse(json);

        var reply = await RegisterAsync(body.ToJsonString());

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]![0]!["path"]!.GetValue<string>().ShouldBe(field);
    }

    [Fact]
    public async Task Rejects_a_body_that_is_not_json()
    {
        var reply = await RegisterAsync("{ esto no es JSON");

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_JSON");
    }

    [Fact]
    public async Task Allows_five_attempts_a_minute_from_the_same_address()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var response = await client.PostAsync(new Uri(Path, UriKind.Relative), content, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        statuses.Take(5).ShouldAllBe(status => status == HttpStatusCode.BadRequest);
        statuses[5].ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Theory]
    [InlineData("UPDATE dbo.Users SET IDRole = 3")]
    [InlineData("DELETE FROM dbo.Users")]
    public async Task The_application_account_cannot_change_nor_delete_an_account(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
