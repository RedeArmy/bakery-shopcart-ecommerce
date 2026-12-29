using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.SharedKernel;

namespace ShopCart.WebKernel.RateLimiting;

/// <summary>
/// Aplica una política a las rutas de un grupo, con el comportamiento del limitador de Express: la clave es la dirección del cliente
/// (ya resuelta por las cabeceras de nginx, que es el único proxy de confianza) o, si la política lo pide, la cuenta autenticada, las cabeceras <c>RateLimit-*</c> salen en cada
/// respuesta y al pasar el límite se responde 429 con <c>Retry-After</c> y el error del contrato.
/// </summary>
public static class RateLimitFilter
{
    /// <summary>Cuántas veces el límite de un visitante puede sumar la dirección de la que llegan todos sus tokens.</summary>
    private const int VisitorAddressFactor = 3;

    public static TBuilder RequireRateLimit<TBuilder>(this TBuilder builder, RateLimitPolicy policy)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            var now = context.RequestServices.GetRequiredService<IClock>().UtcNow;
            var store = context.RequestServices.GetRequiredService<IRateLimitStore>();
            var client = ClientKey(context, policy);
            var hit = store.Hit($"{policy.Name}:{client}", policy.Window, now);

            // Lo que este proceso ya rechaza no llega a la base: su cuenta nunca es mayor que la de todas las réplicas juntas
            if (policy.Shared && hit.Count <= policy.Limit)
            {
                hit = await SharedHitAsync(context, $"{policy.Name}:{client}", policy.Window, now) ?? hit;
            }

            // El token del visitante lo elige el cliente: con uno nuevo en cada solicitud tendría un cupo nuevo cada vez. Por eso
            // además cuenta su dirección, con un margen para que varios visitantes tras una misma red no se estorben entre sí
            var addressExceeded = false;
            if (client.StartsWith("visitor:", StringComparison.Ordinal))
            {
                var address = store.Hit($"{policy.Name}:ip-of-visitors:{Address(context)}", policy.Window, now);
                addressExceeded = address.Count > policy.Limit * VisitorAddressFactor;
                if (addressExceeded)
                {
                    hit = address;
                }
            }

            var resetSeconds = Math.Max(1, (int)Math.Ceiling((hit.ResetAt - now).TotalSeconds));
            context.Response.Headers["RateLimit-Limit"] = policy.Limit.ToString(CultureInfo.InvariantCulture);
            context.Response.Headers["RateLimit-Remaining"] = Math.Max(0, policy.Limit - hit.Count).ToString(CultureInfo.InvariantCulture);
            context.Response.Headers["RateLimit-Reset"] = resetSeconds.ToString(CultureInfo.InvariantCulture);

            if (!addressExceeded && hit.Count <= policy.Limit)
            {
                return await next(invocation);
            }

            context.Response.Headers.RetryAfter = resetSeconds.ToString(CultureInfo.InvariantCulture);
            return ApiResults.TooManyRequests(context);
        });

    // Si el contador compartido no responde, queda el de este proceso: el inicio de sesión no depende de él para rechazar
    private static async Task<RateLimitHit?> SharedHitAsync(HttpContext context, string key, TimeSpan window, DateTimeOffset now)
    {
        try
        {
            return await context.RequestServices.GetRequiredService<ISharedRateLimitStore>()
                .HitAsync(key, window, now, context.RequestAborted);
        }
        catch (DbException failure)
        {
            var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RateLimitFilter));
            SharedUnavailable(log, failure);
            return null;
        }
    }

    private static readonly Action<ILogger, Exception?> SharedUnavailable = LoggerMessage.Define(
        LogLevel.Warning, new EventId(1, nameof(SharedUnavailable)), "The shared rate limit is unavailable; this instance counts on its own");

    // La cuenta que presentó el token (su sub) si la política cuenta por cuenta y hay sesión; en cualquier otro caso, la dirección del cliente
    private static string ClientKey(HttpContext context, RateLimitPolicy policy)
    {
        if (policy.PerAccount && context.User.FindFirst("sub")?.Value is { Length: > 0 } account)
        {
            return $"user:{account}";
        }

        if (policy.VisitorHeader is { } header && context.Request.Headers[header].ToString() is { Length: > 0 } visitor)
        {
            return $"visitor:{visitor}";
        }

        return $"ip:{Address(context)}";
    }

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>Registra el almacén de contadores; el Host lo llama una vez.</summary>
    public static IServiceCollection AddRateLimiting(this IServiceCollection services)
    {
        services.AddSingleton<IRateLimitStore, MemoryRateLimitStore>();
        return services;
    }
}
