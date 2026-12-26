using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ShopCart.WebKernel.Idempotency;

/// <summary>
/// El mismo comportamiento que el middleware de Express: la respuesta de una solicitud con <c>Idempotency-Key</c> se guarda antes de
/// enviarla y se reproduce si la llave se repite. Un 5xx o una excepción no se guardan y la llave queda libre para reintentar.
/// Va después de la autenticación (el ámbito es la cuenta) y del límite de tasa.
/// </summary>
public static partial class IdempotencyFilter
{
    private const string KeyHeader = "Idempotency-Key";
    private const string VisitorHeader = "X-Cart-Token";
    private const int MaxRouteLength = 200;

    [GeneratedRegex(@"^[\w-]{8,64}$", RegexOptions.ECMAScript)]
    private static partial Regex KeyFormat();

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not store the idempotent response of {Scope}")]
    private static partial void CouldNotStore(ILogger logger, Exception exception, string scope);

    /// <summary>El ámbito aísla las llaves entre personas: <c>U:id</c> para una cuenta y <c>G:token</c> para un visitante con su token de carrito.</summary>
    private static string? ScopeOf(HttpContext context)
    {
        if (context.User.FindFirst("sub")?.Value is { Length: > 0 } account)
        {
            return $"U:{account}";
        }

        return context.Request.Headers[VisitorHeader].ToString() is { Length: > 0 } visitor ? $"G:{visitor}" : null;
    }

    /// <param name="required">Con <c>true</c> la llave es obligatoria; si no, solo se respeta cuando el cliente la envía.</param>
    public static TBuilder RequireIdempotency<TBuilder>(this TBuilder builder, bool required)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            var key = context.Request.Headers[KeyHeader].ToString();
            if (key.Length == 0)
            {
                return required
                    ? Refuse(context, StatusCodes.Status400BadRequest, "IDEMPOTENCY_KEY_REQUIRED", "The Idempotency-Key header is required")
                    : await next(invocation);
            }

            if (!KeyFormat().IsMatch(key))
            {
                return Refuse(context, StatusCodes.Status400BadRequest, "IDEMPOTENCY_KEY_INVALID", "The Idempotency-Key must have 8 to 64 letters, digits, hyphens or underscores");
            }

            var scope = ScopeOf(context);
            if (scope is null)
            {
                return Refuse(context, StatusCodes.Status400BadRequest, "IDEMPOTENCY_SCOPE_MISSING", "An idempotent request needs a session or a cart token");
            }

            var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? context.Request.Path.Value ?? "/";
            var identity = new IdempotencyIdentity(scope, context.Request.Method, route.Length > MaxRouteLength ? route[..MaxRouteLength] : route, key);
            var store = context.RequestServices.GetRequiredService<IIdempotencyStore>();
            var begun = await store.BeginAsync(identity, await HashAsync(context.Request), context.RequestAborted);

            switch (begun.Outcome)
            {
                case IdempotencyOutcome.Mismatch:
                    return Refuse(context, StatusCodes.Status422UnprocessableEntity, "IDEMPOTENCY_KEY_REUSED", "The key was already used with a different request");
                case IdempotencyOutcome.InProgress:
                    context.Response.Headers.RetryAfter = (begun.RetryAfterSeconds ?? 1).ToString(CultureInfo.InvariantCulture);
                    return Refuse(context, StatusCodes.Status409Conflict, "REQUEST_IN_PROGRESS", "The same request is still being processed");
                case IdempotencyOutcome.Replay:
                    context.Response.Headers["Idempotent-Replayed"] = "true";
                    return Results.Text(begun.ResponseBody ?? "null", "application/json", Encoding.UTF8, begun.HttpStatus ?? StatusCodes.Status200OK);
                default:
                    return await ExecuteAsync(invocation, next, store, identity);
            }
        });

    private static IResult Refuse(HttpContext context, int status, string code, string message) =>
        ApiResults.Failure(context, status, code, message);

    private static async ValueTask<object?> ExecuteAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next, IIdempotencyStore store, IdempotencyIdentity identity)
    {
        var context = invocation.HttpContext;
        object? result = null;
        var finished = false;
        try
        {
            result = await next(invocation);
            finished = true;
        }
        finally
        {
            // Una excepción sigue su camino; antes se libera la llave para que el cliente pueda reintentar
            if (!finished)
            {
                await TryStoreAsync(context, identity, () => store.FailAsync(identity, CancellationToken.None));
            }
        }

        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        var json = context.RequestServices.GetRequiredService<IOptions<JsonOptions>>().Value.SerializerOptions;
        var value = (result as IValueHttpResult)?.Value;
        var body = JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object), json);

        // Se guarda aunque el cliente ya se haya ido: el cambio está hecho y el reintento debe encontrar su resultado
        await TryStoreAsync(context, identity, () => status < StatusCodes.Status500InternalServerError
            ? store.CompleteAsync(identity, status, body, CancellationToken.None)
            : store.FailAsync(identity, CancellationToken.None));
        return result;
    }

    // Un fallo al guardar no debe perder la respuesta ya calculada; la llave se recupera sola a los 60 segundos
    private static async Task TryStoreAsync(HttpContext context, IdempotencyIdentity identity, Func<Task> store)
    {
        try
        {
            await store();
        }
#pragma warning disable CA1031 // cualquier fallo del almacén se registra y la respuesta sale igual
        catch (Exception exception)
#pragma warning restore CA1031
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ShopCart.Idempotency");
            CouldNotStore(logger, exception, identity.Scope);
        }
    }

    // La huella cubre método, ruta y cuerpo: la misma llave con otro contenido es un error y no un reintento
    private static async Task<string> HashAsync(HttpRequest request)
    {
        if (request.HasFormContentType)
        {
            return await HashFormAsync(request);
        }

        request.EnableBuffering();
        using var content = new MemoryStream();
        await content.WriteAsync(Encoding.UTF8.GetBytes($"{request.Method}\n{request.Path.Value}\n"));
        await request.Body.CopyToAsync(content);
        request.Body.Position = 0;
        return Convert.ToHexStringLower(SHA256.HashData(content.ToArray()));
    }

    // En un formulario el separador cambia en cada envío: la huella cubre sus campos y la de cada archivo (docs/api/conventions.md)
    private static async Task<string> HashFormAsync(HttpRequest request)
    {
        var form = await request.ReadFormAsync(request.HttpContext.RequestAborted);
        List<string[]> parts = [[request.Method, request.Path.Value ?? string.Empty]];
        parts.AddRange(form.OrderBy(field => field.Key, StringComparer.Ordinal).Select(field => new[] { field.Key, field.Value.ToString() }));
        foreach (var file in form.Files.OrderBy(file => file.Name, StringComparer.Ordinal))
        {
            await using var stream = file.OpenReadStream();
            parts.Add([file.Name, Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, request.HttpContext.RequestAborted))]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));
    }
}
