// cspell:ignore Informe informes
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Platform.Features.ReportCspViolation;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Los informes de la Content-Security-Policy: los dos formatos del navegador, lo que se guarda de ellos y los topes de la ruta pública.
/// </summary>
public sealed class CspReportTests
{
    private const string Path = "/api/v1/platform/csp-reports";

    private sealed class CapturingProvider : ILoggerProvider
    {
        public List<string> Lines { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Capture(categoryName, Lines);

        public void Dispose()
        {
        }

        private sealed class Capture(string category, List<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (category == "ShopCart.Security.CspReports")
                {
                    lock (lines)
                    {
                        lines.Add($"{logLevel}: {formatter(state, exception)}");
                    }
                }
            }
        }
    }

    private static (HttpClient Client, CapturingProvider Logs) Start()
    {
        var logs = new CapturingProvider();
        var factory = new ApiFactory().WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<ILoggerProvider>(logs)));
        return (factory.CreateClient(), logs);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string contentType = "application/csp-report")
    {
        using var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        return await client.PostAsync(Path, content, TestContext.Current.CancellationToken);
    }

    private const string Legacy = """
        {"csp-report":{"document-uri":"https://shop.example/checkout?token=abc#frag","blocked-uri":"https://evil.example/x.js?session=secret",
        "violated-directive":"script-src-elem 'self'","effective-directive":"script-src-elem","disposition":"report","original-policy":"default-src 'self'"}}
        """;

    [Fact]
    public void Reads_the_report_uri_format_and_drops_the_query_and_the_fragment()
    {
        var violation = CspViolations.Read(JsonNode.Parse(Legacy)).ShouldHaveSingleItem();

        violation.Directive.ShouldBe("script-src-elem");
        violation.Blocked.ShouldBe("https://evil.example/x.js");
        violation.Document.ShouldBe("https://shop.example/checkout");
        violation.Disposition.ShouldBe("report");
    }

    [Fact]
    public void Reads_the_reporting_api_format_and_ignores_other_report_types()
    {
        var body = JsonNode.Parse("""
            [
              {"type":"deprecation","url":"https://shop.example/","body":{"id":"x"}},
              {"type":"csp-violation","url":"https://shop.example/","body":{"documentURL":"https://shop.example/cart","blockedURL":"inline",
               "effectiveDirective":"script-src-elem","disposition":"report","sourceFile":"https://shop.example/assets/app.js?v=1"}}
            ]
            """);

        var violation = CspViolations.Read(body).ShouldHaveSingleItem();

        violation.Blocked.ShouldBe("inline");
        violation.Source.ShouldBe("https://shop.example/assets/app.js");
        violation.Document.ShouldBe("https://shop.example/cart");
    }

    [Fact]
    public void Keeps_the_kind_of_a_data_or_blob_address_and_never_its_content()
    {
        var data = CspViolations.Read(JsonNode.Parse("""{"csp-report":{"blocked-uri":"data:text/html;base64,PHNjcmlwdD5hbGVydCgxKTwvc2NyaXB0Pg=="}}""")).ShouldHaveSingleItem();
        var blob = CspViolations.Read(JsonNode.Parse("""{"csp-report":{"blocked-uri":"blob:https://shop.example/1234-5678"}}""")).ShouldHaveSingleItem();

        data.Blocked.ShouldBe("data:");
        blob.Blocked.ShouldBe("blob:");
    }

    [Fact]
    public void Cleans_what_could_forge_a_log_line_and_cuts_long_values()
    {
        var hostile = new JsonObject
        {
            ["csp-report"] = new JsonObject
            {
                ["effective-directive"] = "script-src\r\nfail: forged line",
                ["blocked-uri"] = "https://evil.example/" + new string('a', 500) + "\nINJECTED",
                ["disposition"] = "enforce; rm -rf",
            },
        };

        var violation = CspViolations.Read(hostile).ShouldHaveSingleItem();

        violation.Directive.ShouldBe("unknown");
        violation.Disposition.ShouldBe("unknown");
        violation.Blocked.Length.ShouldBeLessThanOrEqualTo(200);
        violation.Blocked.ShouldNotContain("\n");
        violation.Blocked.ShouldNotContain("INJECTED");
    }

    [Fact]
    public void Reads_at_most_ten_reports_and_nothing_from_a_shape_it_does_not_know()
    {
        var many = new JsonArray();
        for (var index = 0; index < 50; index++)
        {
            many.Add(new JsonObject { ["type"] = "csp-violation", ["body"] = new JsonObject { ["effectiveDirective"] = "img-src" } });
        }

        CspViolations.Read(many).Count.ShouldBe(CspViolations.MaxPerRequest);
        CspViolations.Read(JsonNode.Parse("""{"unrelated":true}""")).ShouldBeEmpty();
        CspViolations.Read(JsonNode.Parse("42")).ShouldBeEmpty();
        CspViolations.Read(null).ShouldBeEmpty();
    }

    [Fact]
    public async Task Accepts_a_report_without_credentials_and_logs_one_clean_line()
    {
        var (client, logs) = Start();

        using var reply = await PostAsync(client, Legacy);

        reply.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var line = logs.Lines.ShouldHaveSingleItem();
        line.ShouldStartWith("Warning: CSP violation (report): script-src-elem blocked https://evil.example/x.js on https://shop.example/checkout");
        line.ShouldNotContain("secret");
        line.ShouldNotContain("token=abc");
    }

    [Theory]
    [InlineData("application/reports+json")]
    [InlineData("application/json")]
    [InlineData("application/csp-report; charset=utf-8")]
    public async Task Accepts_the_three_content_types_a_browser_uses(string contentType)
    {
        var (client, _) = Start();
        var body = contentType.StartsWith("application/reports", StringComparison.Ordinal)
            ? """[{"type":"csp-violation","body":{"effectiveDirective":"img-src","blockedURL":"https://x.example/a.png"}}]"""
            : Legacy;

        using var reply = await PostAsync(client, body, contentType);

        reply.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Refuses_another_content_type_malformed_json_and_a_body_above_16_kib_as_the_contract_says()
    {
        var (client, logs) = Start();
        var contract = OpenApiContract.Load();

        static async Task<(HttpStatusCode Status, JsonNode? Body)> ErrorAsync(HttpResponseMessage reply)
        {
            var text = await reply.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            return (reply.StatusCode, JsonNode.Parse(text));
        }

        var (wrongType, wrongTypeBody) = await ErrorAsync(await PostAsync(client, Legacy, "text/plain"));
        var (malformed, malformedBody) = await ErrorAsync(await PostAsync(client, "{not json"));
        var (large, largeBody) = await ErrorAsync(await PostAsync(client, new string(' ', ReportCspViolationEndpoint.MaxBodyBytes + 1)));

        wrongType.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        malformed.ShouldBe(HttpStatusCode.BadRequest);
        large.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        contract.Check("POST", Path, 415, wrongTypeBody).ShouldBeEmpty();
        contract.Check("POST", Path, 400, malformedBody).ShouldBeEmpty();
        contract.Check("POST", Path, 413, largeBody).ShouldBeEmpty();
        logs.Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task Limits_the_reports_per_address()
    {
        var (client, _) = Start();
        HttpStatusCode last = HttpStatusCode.NoContent;
        for (var index = 0; index < 61; index++)
        {
            using var reply = await PostAsync(client, Legacy);
            last = reply.StatusCode;
        }

        last.ShouldBe(HttpStatusCode.TooManyRequests);
    }
}
