namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Sonda de salud para el contenedor: la imagen no trae shell ni curl, así que el propio ejecutable se consulta a sí mismo
/// (<c>dotnet ShopCart.Host.dll --healthcheck</c>) y termina con 0 si el servicio responde y con 1 si no.
/// </summary>
internal static class HealthProbe
{
    public const string Argument = "--healthcheck";

    private const string DefaultPort = "8080";

    public static Uri AddressFor(string? configuredPorts)
    {
        // ASPNETCORE_HTTP_PORTS admite varios puertos separados por punto y coma: basta con el primero
        var first = configuredPorts?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return new Uri($"http://127.0.0.1:{first ?? DefaultPort}/health/live");
    }

    public static async Task<bool> ProbeAsync(HttpClient client, Uri address, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(address, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public static async Task<int> RunAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        var address = AddressFor(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS"));
        return await ProbeAsync(client, address, CancellationToken.None) ? 0 : 1;
    }
}
