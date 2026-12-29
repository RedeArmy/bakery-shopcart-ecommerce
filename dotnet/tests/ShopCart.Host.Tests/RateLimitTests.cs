using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopCart.SharedKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Límite de lecturas públicas del catálogo: 120 por minuto por IP, con las cabeceras y el error del contrato.</summary>
[Trait("Category", "Database")]
public sealed class RateLimitTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const int Limit = 120;

    // No toca la base: la validación del identificador responde 400 antes de leerla, y aun así la solicitud cuenta
    private const string Cheap = "/api/v1/products/abc";

    private readonly ManualClock _clock = new();
    private WebApplicationFactory<Program>? _factory;

    public ValueTask InitializeAsync()
    {
        _factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host =>
            host.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<IClock>(_clock))));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task Reports_the_limit_what_is_left_and_when_it_resets_on_every_response()
    {
        var first = await Get(Cheap, client: "10.0.0.1");
        var second = await Get(Cheap, client: "10.0.0.1");

        first.Header("RateLimit-Limit").ShouldBe("120");
        first.Header("RateLimit-Remaining").ShouldBe("119");
        first.Header("RateLimit-Reset").ShouldBe("60");
        second.Header("RateLimit-Remaining").ShouldBe("118");
        first.Header("Retry-After").ShouldBeNull();
    }

    [Fact]
    public async Task Answers_429_with_the_exact_wait_and_the_error_of_the_contract_after_the_limit()
    {
        await Exhaust("10.0.0.2");
        _clock.Advance(TimeSpan.FromSeconds(41));

        var rejected = await Get("/api/v1/categories", client: "10.0.0.2");

        rejected.Status.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Header("Retry-After").ShouldBe("19");
        rejected.Header("RateLimit-Remaining").ShouldBe("0");
        rejected.Header("RateLimit-Reset").ShouldBe("19");
        rejected.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("RATE_LIMITED");
        ((string)rejected.Body["error"]!["requestId"]!).ShouldBe(rejected.RequestId);
        OpenApiContract.Load().Check("GET", "/api/v1/categories", 429, rejected.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Admits_the_client_again_when_the_window_ends()
    {
        await Exhaust("10.0.0.3");
        _clock.Advance(TimeSpan.FromSeconds(60));

        var again = await Get(Cheap, client: "10.0.0.3");

        again.Status.ShouldBe(HttpStatusCode.BadRequest);
        again.Header("RateLimit-Remaining").ShouldBe("119");
    }

    [Fact]
    public async Task Counts_each_client_apart_and_the_three_routes_together()
    {
        await Exhaust("10.0.0.4");

        (await Get("/api/v1/products", client: "10.0.0.4")).Status.ShouldBe(HttpStatusCode.TooManyRequests);
        (await Get("/api/v1/products/1", client: "10.0.0.4")).Status.ShouldBe(HttpStatusCode.TooManyRequests);
        (await Get(Cheap, client: "10.0.0.5")).Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Trusts_only_the_address_that_the_edge_appends_to_the_forwarded_chain()
    {
        await Exhaust("5.5.5.5");

        // El cliente puede enviar su propia cadena, pero nginx la reemplaza: lo que cuenta es el último salto
        var spoofed = await Get(Cheap, client: "1.2.3.4, 5.5.5.5");

        spoofed.Status.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Leaves_the_other_routes_alone()
    {
        await Exhaust("10.0.0.6");

        (await Get("/api/v1/branches", client: "10.0.0.6")).Status.ShouldBe(HttpStatusCode.OK);
        (await Get("/health/live", client: "10.0.0.6")).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_visitor_who_changes_the_cart_token_on_every_request_is_stopped_by_the_address()
    {
        // 60 por minuto cada token, pero la dirección suma como mucho el triple
        for (var count = 0; count < 180; count++)
        {
            (await Get("/api/v1/cart", "10.0.1.1", visitor: Guid.NewGuid().ToString())).Status.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }

        var rejected = await Get("/api/v1/cart", "10.0.1.1", visitor: Guid.NewGuid().ToString());

        rejected.Status.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("RATE_LIMITED");
    }

    [Fact]
    public async Task Two_visitors_on_the_same_address_keep_a_limit_of_their_own()
    {
        var first = Guid.NewGuid().ToString();
        var second = Guid.NewGuid().ToString();
        for (var count = 0; count < 60; count++)
        {
            (await Get("/api/v1/cart", "10.0.1.2", visitor: first)).Status.ShouldNotBe(HttpStatusCode.TooManyRequests);
        }

        (await Get("/api/v1/cart", "10.0.1.2", visitor: first)).Status.ShouldBe(HttpStatusCode.TooManyRequests);
        (await Get("/api/v1/cart", "10.0.1.2", visitor: second)).Status.ShouldNotBe(HttpStatusCode.TooManyRequests);
    }

    private async Task Exhaust(string client)
    {
        for (var count = 0; count < Limit; count++)
        {
            (await Get(Cheap, client)).Status.ShouldBe(HttpStatusCode.BadRequest);
        }
    }

    private async Task<Reply> Get(string path, string client, string? visitor = null)
    {
        using var http = _factory!.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", client);
        if (visitor is not null)
        {
            request.Headers.Add("X-Cart-Token", visitor);
        }

        using var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var headers = response.Headers.Concat(response.Content.Headers).ToDictionary(pair => pair.Key, pair => pair.Value.FirstOrDefault(), StringComparer.OrdinalIgnoreCase);
        return new Reply(response.StatusCode, text.StartsWith('{') ? JsonNode.Parse(text) : null, headers);
    }

    private sealed record Reply(HttpStatusCode Status, JsonNode? Body, Dictionary<string, string?> Headers)
    {
        public string? RequestId => Header("X-Request-Id");

        public string? Header(string name) => Headers.GetValueOrDefault(name);
    }

    private sealed class ManualClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

        public void Advance(TimeSpan time) => UtcNow += time;
    }
}
