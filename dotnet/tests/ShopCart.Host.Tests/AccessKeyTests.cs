// cspell:ignore Candidatas
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ShopCart.WebKernel.Authentication;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// La rotación de la llave del token de acceso: el <c>kid</c>, la llave anterior que solo verifica y la validación de la configuración.
/// </summary>
public sealed class AccessKeyTests
{
    private const string Current = TestTokens.Secret;
    private const string Previous = "another-secret-that-is-long-enough-0000000";
    private const string Unknown = "a-third-secret-nobody-configured-0123456789";

    // Express calcula los mismos identificadores: este vector está también en sus pruebas
    private const string CurrentId = "NQUg8MPh";
    private const string PreviousId = "23YdqCZp";

    /// <summary>Una ruta de administración: con un token válido de cliente responde 403 y con uno que no vale, 401, sin tocar la base.</summary>
    private const string AdminPath = "/api/v1/admin/users";

    private static HttpClient ClientWith(string? previous)
    {
        var factory = new ApiFactory().WithWebHostBuilder(builder =>
        {
            if (previous is not null)
            {
                builder.UseSetting("JWT_ACCESS_SECRET_PREVIOUS", previous);
            }
        });
        return factory.CreateClient();
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, AdminPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static string Customer(string secret, string? keyId) => TestTokens.Sign(role: "Customer", secret: secret, keyId: keyId);

    [Fact]
    public void The_key_id_is_stable_short_and_does_not_reveal_the_secret()
    {
        AccessKeys.KeyId(Current).ShouldBe(CurrentId);
        AccessKeys.KeyId(Previous).ShouldBe(PreviousId);
        AccessKeys.KeyId(Current).Length.ShouldBe(8);
        AccessKeys.KeyId(Current).ShouldNotContain(Current[..4]);
    }

    [Fact]
    public void Only_the_key_named_by_the_token_can_have_signed_it()
    {
        var keys = new AccessKeys(Current, Previous);

        keys.Candidates(CurrentId).Select(key => key.Id).ShouldBe([CurrentId]);
        keys.Candidates(PreviousId).Select(key => key.Id).ShouldBe([PreviousId]);
        keys.Candidates("unknown1").ShouldBeEmpty();
        // Sin kid: un token de antes de la rotación; valen las configuradas, la vigente primero
        keys.Candidates(null).Select(key => key.Id).ShouldBe([CurrentId, PreviousId]);
        new AccessKeys(Current, null).Candidates(PreviousId).ShouldBeEmpty();
    }

    [Fact]
    public void The_issuer_signs_with_the_current_key_and_names_it_in_the_header()
    {
        var settings = Options.Create(new AccessTokenSettings { Secret = Current, PreviousSecret = Previous });
        var issuer = new AccessTokenIssuer(settings, new AccessKeys(Current, Previous), new FixedClock(DateTimeOffset.UtcNow));

        var token = issuer.Issue(7, "Customer", 0);

        var header = JsonNode.Parse(Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(token.Split('.')[0])))!;
        header["alg"]!.GetValue<string>().ShouldBe("HS256");
        header["kid"]!.GetValue<string>().ShouldBe(CurrentId);
    }

    [Fact]
    public async Task A_token_signed_with_the_current_key_is_accepted_with_or_without_kid()
    {
        using var client = ClientWith(previous: null);

        (await StatusAsync(client, Customer(Current, CurrentId))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(client, Customer(Current, keyId: null))).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Without_a_previous_key_a_token_of_another_secret_is_refused_whatever_its_kid()
    {
        using var client = ClientWith(previous: null);

        (await StatusAsync(client, Customer(Previous, PreviousId))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(client, Customer(Previous, keyId: null))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task During_a_rotation_the_previous_key_still_verifies_the_tokens_that_were_already_issued()
    {
        using var client = ClientWith(previous: Previous);

        (await StatusAsync(client, Customer(Previous, PreviousId))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(client, Customer(Previous, keyId: null))).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(client, Customer(Current, CurrentId))).ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_kid_that_names_one_key_does_not_let_the_signature_of_another_pass()
    {
        using var client = ClientWith(previous: Previous);

        // Firmado con la anterior pero diciendo que es la vigente, y al revés: el kid manda y la firma no coincide
        (await StatusAsync(client, Customer(Previous, CurrentId))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(client, Customer(Current, PreviousId))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_key_that_is_not_configured_is_refused_with_or_without_kid()
    {
        using var client = ClientWith(previous: Previous);

        (await StatusAsync(client, Customer(Unknown, AccessKeys.KeyId(Unknown)))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(client, Customer(Unknown, keyId: null))).ShouldBe(HttpStatusCode.Unauthorized);
        (await StatusAsync(client, Customer(Current, "unknown1"))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Once_the_previous_key_is_removed_its_tokens_stop_working()
    {
        using var rotating = ClientWith(previous: Previous);
        using var finished = ClientWith(previous: null);
        var token = Customer(Previous, PreviousId);

        (await StatusAsync(rotating, token)).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(finished, token)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("too-short")]
    [InlineData(Current)]
    public async Task A_previous_key_that_is_short_or_equal_to_the_current_one_stops_the_start(string previous)
    {
        var failure = await Should.ThrowAsync<OptionsValidationException>(() => FailedStart.RunAsync(("JWT_ACCESS_SECRET_PREVIOUS", previous)));

        failure.Message.ShouldContain("JWT_ACCESS_SECRET_PREVIOUS");
    }
}
