using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Host.Tests;

/// <summary>
/// Arrancar el Host cuesta mucho más que una petición, así que las peticiones sueltas comparten uno por configuración. Lo único que un Host
/// guarda entre peticiones son los contadores del límite de tasa, que aquí no acumulan: cada petición se cuenta como la primera, como cuando
/// cada una tenía su propio Host. Quien prueba el límite, los registros o las claves crea su <see cref="DatabaseApiFactory"/>.
/// </summary>
internal sealed class SharedHosts(string connectionString) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<(string? StaffSecondFactor, DateTimeOffset? Now), Lazy<WebApplicationFactory<Program>>> _hosts = new();

    public HttpClient CreateClient(string? staffSecondFactor = null, FixedClock? clock = null) =>
        _hosts.GetOrAdd((staffSecondFactor, clock?.UtcNow), key => new Lazy<WebApplicationFactory<Program>>(() => Build(key.StaffSecondFactor, key.Now)))
            .Value.CreateClient();

    public async ValueTask DisposeAsync()
    {
        foreach (var host in _hosts.Values.Where(lazy => lazy.IsValueCreated))
        {
            await host.Value.DisposeAsync();
        }

        _hosts.Clear();
    }

    private WebApplicationFactory<Program> Build(string? staffSecondFactor, DateTimeOffset? now) =>
        new DatabaseApiFactory(connectionString, staffSecondFactor).WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IRateLimitStore, FirstHitRateLimitStore>());
            services.Replace(ServiceDescriptor.Singleton<ISharedRateLimitStore, FirstHitRateLimitStore>());
            if (now is { } instant)
            {
                services.AddSingleton<IClock>(new FixedClock(instant));
            }
        }));

    private sealed class FirstHitRateLimitStore : IRateLimitStore, ISharedRateLimitStore
    {
        public RateLimitHit Hit(string key, TimeSpan window, DateTimeOffset now) => new(1, now + window);

        public Task<RateLimitHit> HitAsync(string key, TimeSpan window, DateTimeOffset now, CancellationToken cancellationToken) =>
            Task.FromResult(Hit(key, window, now));
    }
}
