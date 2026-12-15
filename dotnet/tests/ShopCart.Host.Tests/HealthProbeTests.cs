using System.Net;
using ShopCart.Host.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

public sealed class HealthProbeTests
{
    private static readonly Uri Url = new("http://127.0.0.1:8080/health/live");

    [Fact]
    public async Task Succeeds_when_the_service_answers_ok()
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));

        (await HealthProbe.ProbeAsync(client, Url, TestContext.Current.CancellationToken)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Fails_when_the_service_answers_anything_but_ok(HttpStatusCode status)
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(status)));

        (await HealthProbe.ProbeAsync(client, Url, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public async Task Fails_when_the_service_cannot_be_reached()
    {
        using var client = new HttpClient(new StubHandler(_ => throw new HttpRequestException("connection refused")));

        (await HealthProbe.ProbeAsync(client, Url, TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    [Fact]
    public void Builds_the_address_from_the_port_the_container_listens_on()
    {
        HealthProbe.AddressFor("9090").ToString().ShouldBe("http://127.0.0.1:9090/health/live");
        HealthProbe.AddressFor(null).ToString().ShouldBe("http://127.0.0.1:8080/health/live");
        HealthProbe.AddressFor("8080;8443").ToString().ShouldBe("http://127.0.0.1:8080/health/live");
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
