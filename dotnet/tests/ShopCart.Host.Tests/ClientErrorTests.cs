using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Platform.Features.ReportClientError;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Los errores del navegador: qué llega al registro y los topes de la ruta pública.</summary>
public sealed class ClientErrorTests
{
    private const string Path = "/api/v1/platform/client-errors";

    private sealed class CapturingProvider : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (category == "ShopCart.Browser.Errors")
                {
                    lines.Enqueue($"{logLevel}: {formatter(state, exception)}");
                }
            }
        }
    }

    [Fact]
    public async Task A_report_leaves_one_warning_and_the_route_has_a_size_limit()
    {
        var logs = new CapturingProvider();
        using var factory = new ApiFactory();
        using var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs))).CreateClient();

        (await PostAsync(client, """{"kind":"render","message":"TypeError: boom","page":"/cart"}""")).ShouldBe(HttpStatusCode.NoContent);
        (await PostAsync(client, """{"kind":"render"}""")).ShouldBe(HttpStatusCode.NoContent);
        (await PostAsync(client, "{")).ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync(client, $$"""{"message":"{{new string('a', 9000)}}"}""")).ShouldBe(HttpStatusCode.RequestEntityTooLarge);

        logs.Lines.ShouldHaveSingleItem().ShouldStartWith("Warning: Browser error (render): TypeError: boom on /cart");
    }

    [Fact]
    public void Addresses_lose_their_query_and_emails_and_line_breaks_are_not_kept()
    {
        var error = ClientErrors.Read(JsonNode.Parse("""
            {"kind":"nope","message":"Failed for ana@example.com\nFAKE LINE","page":"/orders?token=abc",
             "stack":"at load (https://shop.example/app.js?v=secret:3:1)"}
            """)).ShouldNotBeNull();

        error.Kind.ShouldBe("unknown");
        error.Message.ShouldBe("Failed for [email] FAKE LINE");
        error.Page.ShouldBe("/orders");
        error.Stack.ShouldBe("at load (https://shop.example/app.js:3:1)");
    }

    private static async Task<HttpStatusCode> PostAsync(HttpClient client, string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(Path, content, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
