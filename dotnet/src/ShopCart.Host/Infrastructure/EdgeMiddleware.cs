using System.Net;
using Microsoft.AspNetCore.Http.Features;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Lo que hacía nginx cuando delante hay un proxy ajeno (ADR-0048): solo entra lo que trae su secreto, la dirección del cliente es la
/// que él dice, hay un tope grueso por dirección y por tamaño, y cada respuesta lleva las cabeceras de seguridad. Las sondas de salud
/// las hace la plataforma sin pasar por el proxy: no piden el secreto ni cuentan.
/// </summary>
internal sealed class EdgeMiddleware(RequestDelegate next, EdgeSettings settings, IRateLimitStore limits, IClock clock)
{
    public const string SecretHeader = "X-Edge-Secret";
    public const string ClientAddressHeader = "X-Real-IP";

    /// <summary>Peticiones por minuto y dirección, como la zona general de nginx. Las políticas finas siguen en cada ruta.</summary>
    public const int RequestsPerMinute = 300;

    // El mismo margen que client_max_body_size: un comprobante de 5 MB más los campos del formulario
    private const long MaximumBodyBytes = 6 * 1024 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(AddSecurityHeaders, context);

        var presented = context.Request.Headers[SecretHeader].ToString();
        // El secreto no sigue adelante: nada de lo que venga después puede registrarlo
        context.Request.Headers.Remove(SecretHeader);

        if (!context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
        {
            if (!settings.Accepts(presented))
            {
                await ApiResults.Failure(context, StatusCodes.Status403Forbidden, "DIRECT_ACCESS_REFUSED",
                    "This service only answers through the shop").ExecuteAsync(context);
                return;
            }

            // Solo se cree a quien trajo el secreto: de cualquier otro, la cabecera es lo que quiera escribir
            if (IPAddress.TryParse(context.Request.Headers[ClientAddressHeader].ToString(), out var client))
            {
                context.Connection.RemoteIpAddress = client;
            }

            var now = clock.UtcNow;
            var hit = limits.Hit($"edge:ip:{context.Connection.RemoteIpAddress}", TimeSpan.FromMinutes(1), now);
            if (hit.Count > RequestsPerMinute)
            {
                context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling((hit.ResetAt - now).TotalSeconds))
                    .ToString(System.Globalization.CultureInfo.InvariantCulture);
                await ApiResults.TooManyRequests(context).ExecuteAsync(context);
                return;
            }
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
        {
            size.MaxRequestBodySize = MaximumBodyBytes;
        }

        await next(context);
    }

    // Al empezar la respuesta y sin pisar lo que puso la ruta, como la descarga de un comprobante
    private static Task AddSecurityHeaders(object state)
    {
        var context = (HttpContext)state;
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
        headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'");
        // El proxy puede guardar respuestas en su red: ninguna de la API se guarda
        headers.TryAdd("Cache-Control", "no-store");
        if (context.Request.IsHttps)
        {
            headers.TryAdd("Strict-Transport-Security", "max-age=31536000");
        }

        return Task.CompletedTask;
    }
}
