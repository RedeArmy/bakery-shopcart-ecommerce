using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>
/// Las respuestas de las lecturas públicas del catálogo, guardadas unos segundos en esta instancia para que las visitas no lleguen
/// todas a la base (FD-07). Quien ya tiene la respuesta pregunta con <c>If-None-Match</c> y recibe un 304 sin cuerpo.
/// <para>
/// <c>CATALOGUE_CACHE_SECONDS</c> dice cuánto duran (0 la apaga). Los cambios del catálogo hechos en esta instancia la vacían; las
/// existencias que mueven los pedidos y el inventario se ven, a lo sumo, ese tiempo después: el cobro las vuelve a comprobar.
/// </para>
/// </summary>
internal sealed class CatalogueCache : IDisposable
{
    public const string Setting = "CATALOGUE_CACHE_SECONDS";

    // Las búsquedas libres crean claves sin fin: el total y cada respuesta tienen tope
    private const int TotalBytes = 16 * 1024 * 1024;
    private const int EntryBytes = 512 * 1024;

    private readonly MemoryCache _entries = new(new MemoryCacheOptions { SizeLimit = TotalBytes });
    private long _generation;

    public CatalogueCache(IConfiguration configuration)
    {
        var configured = configuration[Setting];
        var seconds = 15;
        if (!string.IsNullOrWhiteSpace(configured)
            && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds > 300))
        {
            throw new InvalidOperationException($"{Setting} must be a whole number from 0 to 300.");
        }

        Lifetime = TimeSpan.FromSeconds(seconds);
    }

    public TimeSpan Lifetime { get; }

    /// <summary>La generación va en la clave: una lectura que empezó antes de un cambio no deja su respuesta vieja a la vista.</summary>
    public string Key(HttpRequest request) =>
        string.Create(CultureInfo.InvariantCulture, $"{Interlocked.Read(ref _generation)}:{request.Path}{request.QueryString}");

    public CachedResponse? Find(string key) => _entries.TryGetValue(key, out CachedResponse? found) ? found : null;

    public void Keep(string key, CachedResponse response)
    {
        if (response.Body.Length <= EntryBytes)
        {
            _entries.Set(key, response, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = Lifetime, Size = response.Body.Length });
        }
    }

    public void Clear()
    {
        Interlocked.Increment(ref _generation);
        _entries.Clear();
    }

    public void Dispose() => _entries.Dispose();
}

internal sealed record CachedResponse(byte[] Body, string ContentType, string Tag) : IResult
{
    public static CachedResponse From(byte[] body, string contentType) =>
        new(body, contentType, $"\"{Convert.ToHexString(SHA256.HashData(body).AsSpan(0, 16))}\"");

    public async Task ExecuteAsync(HttpContext httpContext)
    {
        var response = httpContext.Response;
        response.Headers.ETag = Tag;
        // El navegador puede guardarla, pero pregunta cada vez: lo que cambia se ve en cuanto caduca aquí
        response.Headers.CacheControl = "no-cache";
        if (httpContext.Request.Headers.IfNoneMatch.ToString().Contains(Tag, StringComparison.Ordinal))
        {
            response.StatusCode = StatusCodes.Status304NotModified;
            return;
        }

        response.ContentType = ContentType;
        response.ContentLength = Body.Length;
        await response.Body.WriteAsync(Body, httpContext.RequestAborted);
    }
}

/// <summary>Responde desde <see cref="CatalogueCache"/> y guarda lo que la ruta contesta con un 200.</summary>
internal sealed class CatalogueCacheFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var cache = http.RequestServices.GetRequiredService<CatalogueCache>();
        if (cache.Lifetime == TimeSpan.Zero)
        {
            return await next(context);
        }

        var key = cache.Key(http.Request);
        if (cache.Find(key) is { } kept)
        {
            return kept;
        }

        var result = await next(context);
        var response = result switch
        {
            IStatusCodeHttpResult { StatusCode: not (null or StatusCodes.Status200OK) } => null,
            ContentHttpResult { ResponseContent: { } text, ContentType: { } type } => CachedResponse.From(Encoding.UTF8.GetBytes(text), type),
            IValueHttpResult { Value: { } value } => CachedResponse.From(
                JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), http.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions),
                "application/json; charset=utf-8"),
            _ => null,
        };
        if (response is null)
        {
            return result;
        }

        cache.Keep(key, response);
        return response;
    }
}
