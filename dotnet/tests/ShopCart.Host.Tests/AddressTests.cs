// Direcciones y nombres en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>/api/v1/addresses</c>: la libreta de direcciones del cliente. Responde y deja la base como <c>SP_Addresses_*</c>, y ninguna
/// cuenta puede ver ni cambiar las direcciones de otra.
/// </summary>
[Trait("Category", "Database")]
public sealed class AddressTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/addresses";

    private int _ana;
    private int _luis;

    public async ValueTask InitializeAsync()
    {
        _ana = await CustomerAsync("ana@direcciones.test");
        _luis = await CustomerAsync("luis@direcciones.test");
        await database.ExecuteAsync($"DELETE FROM dbo.Addresses WHERE IDUser IN ({_ana}, {_luis})");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<int> CustomerAsync(string email)
    {
        await database.ExecuteAsync($"IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'{email}') INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'{email}', N'x', N'Cliente');");
        return (int)(await database.QueryAsync($"SELECT IDUser FROM dbo.Users WHERE Email = N'{email}'"))[0]["IDUser"]!;
    }

    private static string Token(int user) => TestTokens.Sign("Customer", user.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static string Body(string label, string phone = "5555-0000", bool? isActive = null)
    {
        var body = new JsonObject
        {
            ["label"] = label,
            ["recipient"] = "Ana",
            ["phone"] = phone,
            ["line1"] = "5a avenida 10-20",
            ["line2"] = "   ",
            ["municipality"] = "Guatemala",
            ["department"] = "Guatemala",
        };
        if (isActive is not null)
        {
            body["isActive"] = isActive;
        }

        return body.ToJsonString();
    }

    private static string NewKey() => $"prueba-{Guid.NewGuid():N}";

    private Task<ApiWriteResponse> CreateAsync(int user, string body) => ApiClient.SendAsync(database, HttpMethod.Post, Path, Token(user), body, NewKey());

    private async Task<int> CreatedIdAsync(int user, string label)
    {
        var reply = await CreateAsync(user, Body(label));
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idAddress"]!.GetValue<int>();
    }

    private static string Code(ApiWriteResponse reply) => reply.Body!["error"]!["code"]!.GetValue<string>();

    private async Task<Dictionary<string, object?>> RowAsync(int id) =>
        (await database.QueryAsync("SELECT * FROM dbo.Addresses WHERE IDAddress = @id", ("@id", id)))[0];

    [Fact]
    public async Task Lists_only_the_own_active_addresses_as_the_stored_procedure_does()
    {
        await CreatedIdAsync(_ana, "Trabajo");
        var home = await CreatedIdAsync(_ana, "Casa");
        var retired = await CreatedIdAsync(_ana, "Anterior");
        await CreatedIdAsync(_luis, "De Luis");
        await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{retired}", Token(_ana), Body("Anterior", isActive: false));

        var reply = await ApiClient.GetAsync(database, Path, Token(_ana));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var expected = Oracle.Rows(await database.QueryAsync($"EXEC dbo.SP_Addresses_List @IDUser = {_ana}, @IncludeInactive = 0"));
        Oracle.SameJson(reply.Body, expected).ShouldBeTrue($"Served: {reply.Body}\nExpected: {expected.ToJsonString()}");
        reply.Body!.AsArray().Select(address => (string)address!["label"]!).ShouldBe(["Casa", "Trabajo"]);
        reply.Body[0]!["idAddress"]!.GetValue<int>().ShouldBe(home);
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "")]
    [InlineData("PUT", "/1")]
    public async Task Only_a_customer_can_use_it(string method, string suffix)
    {
        var anonymous = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, json: Body("Casa"), key: NewKey());
        var administrator = await ApiClient.SendAsync(database, new HttpMethod(method), Path + suffix, TestTokens.Sign(), Body("Casa"), NewKey());

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        administrator.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Creates_the_address_for_who_holds_the_token()
    {
        var reply = await CreateAsync(_ana, Body("  Casa  "));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        var row = await RowAsync(reply.Body!["idAddress"]!.GetValue<int>());
        row["IDUser"].ShouldBe(_ana);
        row["Label"].ShouldBe("Casa");
        row["Line2"].ShouldBeNull();
        row["Reference"].ShouldBeNull();
        row["IsActive"].ShouldBe(true);
    }

    [Theory]
    [InlineData("""{"recipient":"x","phone":"55550000","line1":"x","municipality":"x","department":"x"}""", "label")]
    [InlineData("""{"label":"x","recipient":"x","phone":"12345","line1":"x","municipality":"x","department":"x"}""", "phone")]
    [InlineData("""{"label":"x","recipient":"x","phone":"5555 cero","line1":"x","municipality":"x","department":"x"}""", "phone")]
    [InlineData("""{"label":"x","recipient":"x","phone":"55550000","line1":"   ","municipality":"x","department":"x"}""", "line1")]
    public async Task Says_which_field_is_wrong(string body, string field)
    {
        var reply = await CreateAsync(_ana, body);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("VALIDATION_ERROR");
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => issue!["path"]!.GetValue<string>()).ShouldContain(field);
        OpenApiContract.Load().Check("POST", Path, 400, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_address_cannot_be_born_retired()
    {
        var reply = await CreateAsync(_ana, Body("Casa", isActive: false));

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        Code(reply).ShouldBe("INVALID_PARAMETER");
    }

    [Fact]
    public async Task Edits_retires_and_recovers_the_own_address()
    {
        var id = await CreatedIdAsync(_ana, "Casa");

        var retired = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token(_ana), Body("Casa nueva", isActive: false));
        var whileRetired = await RowAsync(id);
        var recovered = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token(_ana), Body("Casa nueva"));

        retired.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{id}", 200, retired.Body).ShouldBeEmpty();
        whileRetired["Label"].ShouldBe("Casa nueva");
        whileRetired["IsActive"].ShouldBe(false);
        recovered.Status.ShouldBe(HttpStatusCode.OK);
        (await RowAsync(id))["IsActive"].ShouldBe(true);
    }

    [Fact]
    public async Task The_address_of_another_customer_answers_404_and_stays_as_it_was()
    {
        var id = await CreatedIdAsync(_ana, "Casa");

        var foreign = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/{id}", Token(_luis), Body("Robada"));
        var missing = await ApiClient.SendAsync(database, HttpMethod.Put, $"{Path}/999999", Token(_luis), Body("Robada"));

        foreign.Status.ShouldBe(HttpStatusCode.NotFound);
        missing.Status.ShouldBe(HttpStatusCode.NotFound);
        Code(foreign).ShouldBe("NOT_FOUND");
        (await RowAsync(id))["Label"].ShouldBe("Casa");
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.Addresses")]
    [InlineData("UPDATE dbo.Addresses SET IsActive = IsActive")]
    public async Task The_application_account_can_write_what_these_changes_need(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("DELETE FROM dbo.Addresses")]
    [InlineData("UPDATE dbo.Addresses SET IDUser = IDUser")]
    public async Task The_application_account_cannot_write_anything_else(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
