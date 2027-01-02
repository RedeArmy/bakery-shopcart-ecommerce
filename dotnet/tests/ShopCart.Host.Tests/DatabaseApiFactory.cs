using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopCart.Host.Infrastructure;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Host.Tests;

/// <summary>
/// El Host real apuntando a la base de pruebas con el esquema completo. Los contadores compartidos del límite de tasa se guardan en esa
/// base, así que cada factoría cuenta aparte salvo que reciba el mismo <paramref name="rateLimitScope"/> que otra.
/// </summary>
public sealed class DatabaseApiFactory(string connectionString, string? staffSecondFactor = null, string? rateLimitScope = null, int catalogueCacheSeconds = 0)
    : WebApplicationFactory<Program>
{
    private readonly string _rateLimitScope = rateLimitScope ?? Guid.NewGuid().ToString("N");

    public static string ProofsDirectoryFor(string connectionString) =>
        Path.Combine(Path.GetTempPath(), "shopcart-proofs-tests", new SqlConnectionStringBuilder(connectionString).InitialCatalog);

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder
            .UseSetting("ConnectionStrings:ShopCart", connectionString)
            .UseSetting("JWT_ACCESS_SECRET", TestTokens.Secret)
            .UseSetting("JWT_REFRESH_PEPPER", TestTokens.Pepper)
            .UseSetting("MFA_ENCRYPTION_KEY", TestTokens.MfaKey)
            // Las pruebas no salen a internet: la comprobación de contraseñas filtradas se prueba aparte, con un servicio simulado
            .UseSetting("BREACHED_PASSWORD_CHECK", "off")
            .UseSetting("STAFF_SECOND_FACTOR", staffSecondFactor ?? "required")
            // Los comprobantes van a una carpeta temporal y no al volumen de la imagen
            .UseSetting("PAYMENT_PROOFS_DIR", ProofsDirectoryFor(connectionString))
            // Los trabajos se ejecutan a mano: un reloj de fondo vencería lo que otra prueba acaba de preparar
            .UseSetting("JOBS_ENABLED", "false")
            // Las pruebas cambian las tablas a mano y leen enseguida: la caché del catálogo se prueba aparte
            .UseSetting("CATALOGUE_CACHE_SECONDS", catalogueCacheSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<ISharedRateLimitStore>(
                provider => new ScopedStore(provider.GetRequiredService<SqlRateLimitStore>(), _rateLimitScope))));

    private sealed class ScopedStore(ISharedRateLimitStore store, string scope) : ISharedRateLimitStore
    {
        public Task<RateLimitHit> HitAsync(string key, TimeSpan window, DateTimeOffset now, CancellationToken cancellationToken) =>
            store.HitAsync($"{scope}:{key}", window, now, cancellationToken);
    }
}
