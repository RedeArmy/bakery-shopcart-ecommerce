// Contraseñas de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Identity.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El alta rechaza las contraseñas filtradas (ADR-0040). El servicio de Have I Been Pwned se simula: aquí no se sale a internet.</summary>
[Trait("Category", "Database")]
public sealed class BreachedPasswordTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Password = "una-clave-filtrada";

#pragma warning disable CA5350, S4790 // SHA-1 es el resumen del protocolo del servicio
    private static string Digest => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(Password)));
#pragma warning restore CA5350, S4790

    private sealed class FakeService(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answer());
        }
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public List<string> Written { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (Written)
            {
                Written.Add(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }

    private static HttpResponseMessage Listing(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private async Task<(HttpStatusCode Status, string Body, string Email, FakeService Service, Lines Log)> RegisterAsync(
        Func<HttpResponseMessage> answer, string check = "on")
    {
        var service = new FakeService(answer);
        var log = new Lines();
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        await using WebApplicationFactory<Program> checking = factory.WithWebHostBuilder(builder => builder
            .UseSetting("BREACHED_PASSWORD_CHECK", check)
            .ConfigureTestServices(services => services.AddLogging(logging => logging.AddProvider(log)))
            .ConfigureTestServices(services => services.AddHttpClient<BreachedPasswords>().ConfigurePrimaryHttpMessageHandler(() => service)));
        using var client = checking.CreateClient();
        var email = $"filtrada-{Guid.NewGuid():N}@registro.test";

        var reply = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password = Password, fullName = "Ana López", termsVersion = ShopCart.SharedKernel.Policies.Version });

        return (reply.StatusCode, await reply.Content.ReadAsStringAsync(), email, service, log);
    }

    private async Task<int> AccountsAsync(string email) =>
        (await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = @email", ("@email", email))).Count;

    [Fact]
    public async Task Refuses_a_password_that_the_service_lists_and_creates_no_account()
    {
        var reply = await RegisterAsync(() => Listing($"0000000000000000000000000000000000A:3\r\n{Digest[5..]}:42\r\n"));

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body.ShouldContain("PASSWORD_BREACHED");
        (await AccountsAsync(reply.Email)).ShouldBe(0);
    }

    [Fact]
    public async Task Sends_only_the_first_five_characters_of_the_digest_with_padding_and_logs_neither()
    {
        var reply = await RegisterAsync(() => Listing(""));

        var request = reply.Service.Requests.ShouldHaveSingleItem();
        request.RequestUri!.ToString().ShouldBe($"https://api.pwnedpasswords.com/range/{Digest[..5]}");
        request.Headers.GetValues("Add-Padding").ShouldBe(["true"]);
        var log = string.Join('\n', reply.Log.Written);
        log.ShouldNotContain("pwnedpasswords");
        log.ShouldNotContain(Password);
    }

    [Theory]
    [InlineData(":0")]
    [InlineData(":0\r\n0000000000000000000000000000000000A:9")]
    public async Task Accepts_a_password_that_only_appears_as_padding(string rest)
    {
        var reply = await RegisterAsync(() => Listing(Digest[5..] + rest));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await AccountsAsync(reply.Email)).ShouldBe(1);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Accepts_the_password_and_says_so_in_the_log_when_the_service_fails(HttpStatusCode status)
    {
        var reply = await RegisterAsync(() => new HttpResponseMessage(status));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        reply.Log.Written.ShouldContain(line => line.Contains("breached password check is unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Accepts_the_password_when_the_service_does_not_answer_in_time()
    {
        var reply = await RegisterAsync(() => throw new TaskCanceledException("timeout"));

        reply.Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Does_not_call_the_service_when_the_check_is_off()
    {
        var reply = await RegisterAsync(() => Listing($"{Digest[5..]}:1"), check: "off");

        reply.Status.ShouldBe(HttpStatusCode.Created);
        reply.Service.Requests.ShouldBeEmpty();
    }
}
