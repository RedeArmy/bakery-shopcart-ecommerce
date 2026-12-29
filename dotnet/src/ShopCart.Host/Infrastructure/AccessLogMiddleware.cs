using System.Diagnostics;
using System.Security.Claims;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Un renglón por petición al terminar: método, ruta, estado, duración, quién la hizo y su requestId. La ruta es la plantilla que declaró el
/// módulo (<c>/api/v1/orders/{orderNumber}</c>) y nunca la dirección real, así que la cadena de consulta, que en el rastreo de un pedido y en las
/// búsquedas del panel lleva correos, no llega al registro. Sustituye a las líneas «Request starting/finished» de ASP.NET Core, que escriben la
/// dirección completa.
/// </summary>
internal sealed partial class AccessLogMiddleware(RequestDelegate next, ILogger<AccessLogMiddleware> logger)
{
    /// <summary>La categoría de ASP.NET Core que escribe la dirección completa; el Host la deja en Warning.</summary>
    public const string FrameworkRequestCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    public const string Unmatched = "unmatched";

    public async Task InvokeAsync(HttpContext context)
    {
        var started = Stopwatch.GetTimestamp();
        // Se leen antes de seguir: cuando hay un error, el manejador de excepciones borra la ruta elegida, sus valores y las cabeceras de la respuesta
        var route = RouteOf(context);
        var requestId = context.Response.Headers[RequestIdMiddleware.HeaderName].ToString();

        try
        {
            await next(context);
        }
        finally
        {
            Write(context, route, requestId, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private void Write(HttpContext context, string route, string requestId, long durationMs)
    {
        var status = context.Response.StatusCode;
        var level = LevelOf(route, status);
        if (logger.IsEnabled(level))
        {
            var userId = context.User.FindFirstValue("sub") ?? "-";
            LogRequest(level, context.Request.Method, route, status, durationMs, userId, requestId);
        }
    }

    private static LogLevel LevelOf(string route, int status)
    {
        // Las sondas de salud llegan cada pocos segundos: en depuración, para no llenar el registro
        if (route.StartsWith("/health", StringComparison.Ordinal))
        {
            return LogLevel.Debug;
        }

        if (status >= StatusCodes.Status500InternalServerError)
        {
            return LogLevel.Error;
        }

        return status >= StatusCodes.Status400BadRequest ? LogLevel.Warning : LogLevel.Information;
    }

    private static string RouteOf(HttpContext context)
    {
        var template = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        if (template is null)
        {
            return Unmatched;
        }

        // La versión ya pasó la restricción de la ruta: escribirla deja /api/v1/... en lugar del marcador
        var version = context.GetRouteValue("version")?.ToString();
        var route = version is null ? template : template.Replace("{version:apiVersion}", version, StringComparison.Ordinal);
        return route.StartsWith('/') ? route : "/" + route;
    }

    [LoggerMessage(Message = "{Method} {Route} answered {StatusCode} in {DurationMs} ms (user {UserId}, request {RequestId})")]
    private partial void LogRequest(LogLevel level, string method, string route, int statusCode, long durationMs, string userId, string requestId);
}
