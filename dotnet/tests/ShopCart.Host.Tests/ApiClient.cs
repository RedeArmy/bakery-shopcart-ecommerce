using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.SharedKernel;

namespace ShopCart.Host.Tests;

/// <summary>Respuesta de la API reducida a lo que comprueban las pruebas.</summary>
internal sealed record ApiResponse(HttpStatusCode Status, JsonNode? Body, string? RequestId);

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
}
