// El correo de ejemplo se arma codificado: no se revisa con el diccionario
// cspell:disable
using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El registro de peticiones: una línea por petición con la plantilla de la ruta, y ningún correo de la cadena de consulta en ninguna línea, sea de
/// la aplicación o de ASP.NET Core.
/// </summary>
[Trait("Category", "Database")]
public sealed class AccessLogTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Mailbox = "rastreo-privado";

    [Theory]
    [InlineData("/api/v1/orders/track?orderNumber=NADA-1&email=" + Mailbox + "%40registro.test", HttpStatusCode.NotFound, "GET /api/v1/orders/track answered 404")]
    [InlineData("/api/v1/orders/track?email=" + Mailbox + "@registro.test", HttpStatusCode.BadRequest, "GET /api/v1/orders/track answered 400")]
    [InlineData("/api/v1/admin/users?search=" + Mailbox + "@registro.test", HttpStatusCode.Unauthorized, "GET /api/v1/admin/users answered 401")]
    [InlineData("/api/v1/no-existe?email=" + Mailbox + "@registro.test", HttpStatusCode.NotFound, "GET /api/{**path} answered 404")]
    [InlineData("/no-existe?email=" + Mailbox + "@registro.test", HttpStatusCode.NotFound, "GET unmatched answered 404")]
    public async Task Logs_the_route_template_and_never_the_query_string(string address, HttpStatusCode status, string line)
    {
        using var logs = new CapturingProvider();
        using var factory = new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(builder => builder
            .ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(address, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(status);
        logs.Lines.ShouldContain(entry => entry.StartsWith(line, StringComparison.Ordinal));
        logs.Lines.ShouldNotContain(entry => entry.Contains(Mailbox, StringComparison.OrdinalIgnoreCase));
    }

    // El manejador de excepciones borra la ruta elegida antes de responder: el renglón del error tiene que conservarla
    [Fact]
    public async Task Keeps_the_route_of_a_request_that_failed()
    {
        using var logs = new CapturingProvider();
        using var factory = new DatabaseApiFactory("Server=127.0.0.1,1;Database=ShopCart;User Id=nadie;Password=Nadie-1234;Connect Timeout=1")
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)));
        using var client = factory.CreateClient();

        client.DefaultRequestHeaders.Add("X-Request-Id", "prueba-500");

        using var response = await client.GetAsync($"/api/v1/orders/track?orderNumber=NADA-1&email={Mailbox}@registro.test", TestContext.Current.CancellationToken);

        ((int)response.StatusCode).ShouldBeGreaterThanOrEqualTo(500);
        logs.Lines.ShouldContain(entry => entry.StartsWith("GET /api/v1/orders/track answered 5", StringComparison.Ordinal) && entry.Contains("request prueba-500", StringComparison.Ordinal));
        logs.Lines.ShouldNotContain(entry => entry.Contains(Mailbox, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Recibe lo mismo que la consola: los filtros de categoría valen para todos los proveedores.</summary>
    private sealed class CapturingProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
