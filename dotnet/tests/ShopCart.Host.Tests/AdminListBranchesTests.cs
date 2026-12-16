// Datos de sucursales en español y tokens de prueba en base64: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// <c>GET /api/v1/admin/branches</c>: la primera ruta protegida que sirve .NET. Prueba la validación del token de acceso con las mismas
/// reglas que Express (HS256, emisor, caducidad sin holgura, rol) y que la lectura devuelve lo mismo que el procedimiento que reemplaza.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class AdminListBranchesTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/admin/branches";

    // Emitidos por createTokenService de Express (jose) con este secreto; caducan en 2100. Si Express cambia lo que firma, estas pruebas lo dicen.
    private const string ExpressSecret = "interop-secret-for-the-golden-vectors-0123456789";
    private const string ExpressAdministrator = "eyJhbGciOiJIUzI1NiJ9.eyJyb2xlIjoiQWRtaW5pc3RyYXRvciIsInN1YiI6IjciLCJpc3MiOiJzaG9wY2FydCIsImlhdCI6MTgwMDAwMDAwMCwiZXhwIjo0MTAyNDQ0ODAwfQ.D9Nip-WpyHXs9xcGCf97GMfrAIe68D6bVViWAZHeE-A";
    private const string ExpressOperator = "eyJhbGciOiJIUzI1NiJ9.eyJyb2xlIjoiT3BlcmF0b3IiLCJzdWIiOiI4IiwiaXNzIjoic2hvcGNhcnQiLCJpYXQiOjE4MDAwMDAwMDAsImV4cCI6NDEwMjQ0NDgwMH0.NRwT-QF4prISjPXh2TOLBz7ZV-CajYuAhli1IGeDjrg";
    private const string ExpressCustomer = "eyJhbGciOiJIUzI1NiJ9.eyJyb2xlIjoiQ3VzdG9tZXIiLCJzdWIiOiI5IiwiaXNzIjoic2hvcGNhcnQiLCJpYXQiOjE4MDAwMDAwMDAsImV4cCI6NDEwMjQ0NDgwMH0.TxLuUB4A81hgcDvQuodTK8ee4DGZDGJPuBi578wOunI";

    // El secreto que genera `npm run up` tiene 28 caracteres (224 bits): Express lo acepta y .NET debe aceptarlo también,
    // aunque su biblioteca pida por defecto 256 bits para HS256. Este vector lo emitió el mismo código de Express.
    private const string GeneratedLengthSecret = "ScShortSecretWithLength28a9a";
    private const string GeneratedLengthAdministrator = "eyJhbGciOiJIUzI1NiJ9.eyJyb2xlIjoiQWRtaW5pc3RyYXRvciIsInN1YiI6IjciLCJpc3MiOiJzaG9wY2FydCIsImlhdCI6MTgwMDAwMDAwMCwiZXhwIjo0MTAyNDQ0ODAwfQ.ZllkAuFifcXNPGLiQvbtLTZALgfuPPj6YybmirmDVNk";

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("DELETE FROM dbo.Orders; DELETE FROM dbo.Branches;");
        await database.ExecuteAsync("""
            INSERT INTO dbo.Branches (Name, Line1, Municipality, Department, Phone, OpeningHours, IsActive) VALUES
              (N'Centro', N'6a avenida 10-20', N'Guatemala', N'Guatemala', N'2222-0000', N'L-V 8:00-17:00', 1),
              (N'Antigua', N'4a calle oriente 3', N'Antigua Guatemala', N'Sacatepéquez', NULL, NULL, 1),
              (N'Cerrada', N'Calle sin salida 1', N'Mixco', N'Guatemala', NULL, NULL, 0);
            """);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Lists_every_branch_including_the_deactivated_ones_as_the_stored_procedure_does()
    {
        var reply = await Get(Path, Bearer(TestTokens.Sign()));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var rows = await database.QueryAsync("EXEC dbo.SP_Branches_List @IncludeInactive = 1");
        Oracle.SameJson(reply.Body, Oracle.Rows(rows)).ShouldBeTrue(reply.Body!.ToJsonString());
        reply.Body.AsArray().Select(branch => (string)branch!["name"]!).ShouldBe(["Antigua", "Centro", "Cerrada"]);
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Answers_401_to_a_request_without_a_token_with_the_error_of_the_contract()
    {
        var reply = await Get(Path, authorization: null);

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        reply.Code.ShouldBe("UNAUTHENTICATED");
        ((string)reply.Body!["error"]!["requestId"]!).ShouldBe(reply.RequestId);
        OpenApiContract.Load().Check("GET", Path, 401, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("Bearer one two")]
    [InlineData("Bearer not-a-token")]
    [InlineData("Token abc")]
    public async Task Answers_401_to_an_authorization_header_that_is_not_a_bearer_token(string header)
    {
        var reply = await Get(Path, header);

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized);
        reply.Code.ShouldBe("TOKEN_INVALID");
    }

    public static TheoryData<string, string> InvalidTokens => new()
    {
        { "expired", TestTokens.Sign(lifetime: TimeSpan.FromSeconds(-30)) },
        { "signed with another secret", TestTokens.Sign(secret: "another-secret-that-is-long-enough-0000000") },
        { "signed with another algorithm", TestTokens.Sign(algorithm: "HS512") },
        { "without a signature", TestTokens.Unsigned() },
        { "with the payload changed after it was signed", TestTokens.TamperedPayload() },
        { "with a truncated signature", TestTokens.TruncatedSignature() },
        { "with an empty signature", TestTokens.EmptySignature() },
        { "from another issuer", TestTokens.Sign(issuer: "someone-else") },
        { "without a role", TestTokens.Sign(withRole: false) },
        { "with a role that does not exist", TestTokens.Sign(role: "Root") },
        { "with a subject that is not a number", TestTokens.Sign(subject: "abc") },
    };

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Answers_401_to_a_token_that_is(string description, string token)
    {
        var reply = await Get(Path, Bearer(token));

        reply.Status.ShouldBe(HttpStatusCode.Unauthorized, description);
        reply.Code.ShouldBe("TOKEN_INVALID", description);
        OpenApiContract.Load().Check("GET", Path, 401, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Customer")]
    [InlineData("Operator")]
    public async Task Answers_403_to_a_valid_token_whose_role_does_not_reach(string role)
    {
        var reply = await Get(Path, Bearer(TestTokens.Sign(role: role)));

        reply.Status.ShouldBe(HttpStatusCode.Forbidden);
        reply.Code.ShouldBe("FORBIDDEN");
        OpenApiContract.Load().Check("GET", Path, 403, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Accepts_the_tokens_that_express_issues_and_applies_their_role()
    {
        (await Get(Path, Bearer(ExpressAdministrator), ExpressSecret)).Status.ShouldBe(HttpStatusCode.OK);
        (await Get(Path, Bearer(ExpressOperator), ExpressSecret)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await Get(Path, Bearer(ExpressCustomer), ExpressSecret)).Status.ShouldBe(HttpStatusCode.Forbidden);
        // Con otro secreto el mismo token no vale
        (await Get(Path, Bearer(ExpressAdministrator))).Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Accepts_a_token_signed_with_the_length_of_secret_that_the_setup_generates()
    {
        var reply = await Get(Path, Bearer(GeneratedLengthAdministrator), GeneratedLengthSecret);

        reply.Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Ignores_a_bad_token_on_a_public_route_like_express_does()
    {
        var reply = await Get("/api/v1/branches", "Bearer garbage");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!.AsArray().Select(branch => (string)branch!["name"]!).ShouldBe(["Antigua", "Centro"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short-secret")]
    public void Refuses_to_start_without_a_secret_of_at_least_24_characters(string? secret)
    {
        using var factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host => host
            .UseSetting("JWT_ACCESS_SECRET", secret ?? string.Empty)
            .UseSetting("Jwt:AccessSecret", string.Empty));

        Should.Throw<OptionsValidationException>(() => factory.CreateClient());
    }

    private static string Bearer(string token) => $"Bearer {token}";

    private async Task<Reply> Get(string path, string? authorization, string secret = TestTokens.Secret)
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host => host.UseSetting("JWT_ACCESS_SECRET", secret));
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var requestId = response.Headers.TryGetValues("X-Request-Id", out var values) ? values.FirstOrDefault() : null;
        return new Reply(response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), requestId);
    }

    private sealed record Reply(HttpStatusCode Status, JsonNode? Body, string? RequestId)
    {
        public string? Code => Body is JsonObject body ? (string?)body["error"]?["code"] : null;
    }
}
