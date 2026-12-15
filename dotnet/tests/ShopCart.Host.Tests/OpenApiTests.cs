using System.Net;
using System.Text.Json;
using Shouldly;

namespace ShopCart.Host.Tests;

public sealed class OpenApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Publishes_one_openapi_document_per_version()
    {
        var response = await _client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        document.RootElement.GetProperty("paths").TryGetProperty("/api/v1/platform/info", out _).ShouldBeTrue();
        document.RootElement.GetProperty("info").GetProperty("version").GetString().ShouldStartWith("1");
    }

    [Fact]
    public async Task Serves_swagger_ui_outside_production()
    {
        var response = await _client.GetAsync("/swagger/index.html", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("swagger-ui");
    }
}
