// Datos de sucursales en español: no se revisan con el diccionario
// cspell:disable
using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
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
public sealed class AdminListBranchesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/branches";

    // Secretos de una sola ejecución: un literal con forma de secreto obliga a enseñar excepciones al escáner. El corto tiene los
    // 28 caracteres (224 bits) del que genera `npm run up`, aunque la biblioteca pida por defecto 256 bits para HS256
    private static readonly string BasicSecret = RandomNumberGenerator.GetHexString(48, lowercase: true);
    private static readonly string GeneratedLengthSecret = RandomNumberGenerator.GetHexString(28, lowercase: true);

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
    public async Task Accepts_a_token_with_only_the_basic_claims_and_applies_its_role()
    {
        var administrator = BasicToken("Administrator", "7", BasicSecret);

        (await Get(Path, Bearer(administrator), BasicSecret)).Status.ShouldBe(HttpStatusCode.OK);
        (await Get(Path, Bearer(BasicToken("Operator", "8", BasicSecret)), BasicSecret)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await Get(Path, Bearer(BasicToken("Customer", "9", BasicSecret)), BasicSecret)).Status.ShouldBe(HttpStatusCode.Forbidden);
        // Con otro secreto el mismo token no vale
        (await Get(Path, Bearer(administrator))).Status.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Accepts_a_token_signed_with_the_length_of_secret_that_the_setup_generates()
    {
        var reply = await Get(Path, Bearer(BasicToken("Administrator", "7", GeneratedLengthSecret)), GeneratedLengthSecret);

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
    public async Task Refuses_to_start_without_a_secret_of_at_least_24_characters(string? secret)
    {
        var failure = await Should.ThrowAsync<OptionsValidationException>(() =>
            FailedStart.RunAsync(("JWT_ACCESS_SECRET", secret ?? string.Empty), ("Jwt:AccessSecret", string.Empty)));

        failure.Message.ShouldContain("JWT_ACCESS_SECRET must be set");
    }

    private static string Bearer(string token) => $"Bearer {token}";

    // Solo rol, sujeto, emisor y fechas, sin «kid» ni «nbf»: la forma de los tokens que emitía Express. Se firma a mano porque la
    // biblioteca se niega a firmar con un secreto de 224 bits
    private static string BasicToken(string role, string subject, string secret)
    {
        var header = Base64Url.EncodeToString("""{"alg":"HS256"}"""u8);
        var payload = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $$"""{"role":"{{role}}","sub":"{{subject}}","iss":"shopcart","iat":1800000000,"exp":4102444800}"""));
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.ASCII.GetBytes($"{header}.{payload}"));
        return $"{header}.{payload}.{Base64Url.EncodeToString(signature)}";
    }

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
