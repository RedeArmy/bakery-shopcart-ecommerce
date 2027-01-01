using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopCart.Host.Infrastructure;
using ShopCart.SharedKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La API detrás de un proxy ajeno, sin nginx (ADR-0048).</summary>
public sealed class EdgeTests : IDisposable
{
    // Una ruta que no toca la base y tiene su propio límite por dirección
    private const string Reports = "/api/v1/platform/csp-reports";
    private const string Missing = "/api/v1/nothing";

    private static readonly string Secret = new('s', 40);

    private readonly ApiFactory _root = new();
    private readonly WebApplicationFactory<Program> _host;

    public EdgeTests() =>
        _host = _root.WithWebHostBuilder(builder => builder
            .UseSetting(EdgeSettings.SecretSetting, Secret)
            .UseSetting("ConnectionStrings:ShopCart", "Server=unused;Database=unused;User Id=unused;Password=unused")
            .UseSetting("JOBS_ENABLED", "false")
            .ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<IClock>(
                new FixedClock(new DateTimeOffset(2026, 3, 2, 9, 0, 0, TimeSpan.Zero))))));

    public void Dispose()
    {
        _host.Dispose();
        _root.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task Refuses_what_does_not_come_through_the_proxy(string? secret)
    {
        using var reply = await SendAsync(HttpMethod.Get, Missing, secret, "203.0.113.7");

        reply.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var body = JsonNode.Parse(await reply.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        body["error"]!["code"]!.GetValue<string>().ShouldBe("DIRECT_ACCESS_REFUSED");
    }

    [Fact]
    public async Task Answers_the_proxy_with_the_security_headers()
    {
        using var reply = await SendAsync(HttpMethod.Get, Missing, Secret, "203.0.113.7");

        reply.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        reply.Headers.GetValues("X-Content-Type-Options").Single().ShouldBe("nosniff");
        reply.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        reply.Headers.GetValues("Referrer-Policy").Single().ShouldBe("strict-origin-when-cross-origin");
        reply.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Health_probes_need_no_secret()
    {
        using var reply = await SendAsync(HttpMethod.Get, "/health/live", null, null);

        reply.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Counts_each_client_the_proxy_names_on_its_own()
    {
        for (var request = 0; request < EdgeMiddleware.RequestsPerMinute; request++)
        {
            using var allowed = await SendAsync(HttpMethod.Get, Missing, Secret, "203.0.113.7");
            allowed.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var limited = await SendAsync(HttpMethod.Get, Missing, Secret, "203.0.113.7");
        using var other = await SendAsync(HttpMethod.Get, Missing, Secret, "203.0.113.8");

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromMinutes(1));
        other.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // Las políticas de cada ruta cuentan la misma dirección: la que dice el proxy, no la de la conexión
    [Fact]
    public async Task The_limit_of_a_route_counts_the_client_the_proxy_names()
    {
        using var first = await SendAsync(HttpMethod.Post, Reports, Secret, "203.0.113.7");
        using var second = await SendAsync(HttpMethod.Post, Reports, Secret, "203.0.113.7");
        using var other = await SendAsync(HttpMethod.Post, Reports, Secret, "203.0.113.8");

        first.Headers.GetValues("RateLimit-Remaining").Single().ShouldBe("59");
        second.Headers.GetValues("RateLimit-Remaining").Single().ShouldBe("58");
        other.Headers.GetValues("RateLimit-Remaining").Single().ShouldBe("59");
    }

    [Fact]
    public async Task The_host_does_not_start_with_a_short_secret()
    {
        var failure = await Should.ThrowAsync<InvalidOperationException>(
            () => FailedStart.RunAsync((EdgeSettings.SecretSetting, "too-short")));

        failure.Message.ShouldContain(EdgeSettings.SecretSetting);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? secret, string? client)
    {
        using var http = _host.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        if (method == HttpMethod.Post)
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        if (secret is not null)
        {
            request.Headers.Add(EdgeMiddleware.SecretHeader, secret);
        }

        if (client is not null)
        {
            request.Headers.Add(EdgeMiddleware.ClientAddressHeader, client);
        }

        return await http.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
