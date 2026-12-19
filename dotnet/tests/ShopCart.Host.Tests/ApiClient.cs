using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.SharedKernel;

namespace ShopCart.Host.Tests;

/// <summary>Respuesta de la API reducida a lo que comprueban las pruebas.</summary>
internal sealed record ApiResponse(HttpStatusCode Status, JsonNode? Body, string? RequestId);

internal sealed record ApiWriteResponse(HttpStatusCode Status, JsonNode? Body, bool Replayed, string? RetryAfter, IReadOnlyList<string>? SetCookies = null);

internal static class ApiClient
{
    /// <summary>Hace una petición GET al Host real, apuntado a la base de pruebas. Con <paramref name="token"/>, como quien lo presenta.</summary>
    public static async Task<ApiResponse> GetAsync(ShopCartDatabaseFixture database, string path, string? token = null, IClock? clock = null)
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        // Con un reloj fijo, lo que depende de «hoy» (el rango por defecto, los carritos abandonados) se puede comparar con la base
        await using var timed = clock is null
            ? factory
            : factory.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton(clock)));
        using var client = timed.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var requestId = response.Headers.TryGetValues("X-Request-Id", out var values) ? values.FirstOrDefault() : null;
        return new ApiResponse(response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), requestId);
    }

    /// <summary>Una escritura con su cuerpo tal cual (para probar también el JSON roto) y, si se da, su llave de idempotencia.</summary>
    public static async Task<ApiWriteResponse> SendAsync(ShopCartDatabaseFixture database, HttpMethod method, string path, string? token = null, string? json = null, string? key = null, string? cookie = null, string? staffSecondFactor = null)
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString, staffSecondFactor);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        }

        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        if (cookie is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var cookies = response.Headers.TryGetValues("Set-Cookie", out var setCookies) ? setCookies.ToList() : [];
        var replayed = response.Headers.Contains("Idempotent-Replayed");
        var retryAfter = response.Headers.TryGetValues("Retry-After", out var values) ? values.FirstOrDefault() : null;
        return new ApiWriteResponse(response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), replayed, retryAfter, cookies);
    }
}
