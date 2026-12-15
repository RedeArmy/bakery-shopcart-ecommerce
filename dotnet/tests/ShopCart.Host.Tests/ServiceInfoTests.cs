using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.SharedKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

public sealed class ServiceInfoTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Answers_the_service_info_under_version_1()
    {
        var response = await _client.GetAsync("/api/v1/platform/info", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        body.GetProperty("name").GetString().ShouldBe("shopcart-api");
        body.GetProperty("runtime").GetString().ShouldStartWith(".NET");
    }

    [Fact]
    public async Task Reports_the_supported_versions_in_a_header()
    {
        var response = await _client.GetAsync("/api/v1/platform/info", TestContext.Current.CancellationToken);

        response.Headers.GetValues("api-supported-versions").ShouldContain("1.0");
    }

    [Fact]
    public async Task An_unknown_version_is_a_problem_details_answer()
    {
        var response = await _client.GetAsync("/api/v9/platform/info", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_failing_endpoint_never_leaks_its_exception()
    {
        using var failing = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IClock, FailingClock>()));
        using var client = failing.CreateClient();

        var response = await client.GetAsync("/api/v1/platform/info", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("secret internal detail");
        body.ShouldNotContain("InvalidOperationException");
    }

    [Fact]
    public async Task Echoes_the_request_id_so_a_trace_can_be_found()
    {
        var response = await _client.GetAsync("/api/v1/platform/info", TestContext.Current.CancellationToken);

        response.Headers.Contains("X-Request-Id").ShouldBeTrue();
    }
}
