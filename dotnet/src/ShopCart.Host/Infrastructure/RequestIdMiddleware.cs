using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Da a cada solicitud un identificador que viaja en la respuesta y en la traza. Se acepta el que envía el borde (nginx)
/// solo si tiene una forma segura; si no, se genera uno, para que nadie inyecte texto en los registros.
/// </summary>
internal sealed partial class RequestIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Request-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var requestId = SafeId().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");

        context.Response.Headers[HeaderName] = requestId;
        Activity.Current?.SetTag("request.id", requestId);

        await next(context);
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
    private static partial Regex SafeId();
}
