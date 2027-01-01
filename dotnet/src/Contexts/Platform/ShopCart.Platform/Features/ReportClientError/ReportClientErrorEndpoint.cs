using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Platform.Features.ReportClientError;

/// <summary>
/// <c>POST /api/v1/platform/client-errors</c>: los errores que el navegador no pudo tratar. Sin ella nadie sabría que una pantalla se rompió.
/// Es pública (una visita sin sesión también falla), limitada por dirección y por tamaño, y solo deja una línea de registro (ADR-0049).
/// </summary>
internal static partial class ReportClientErrorEndpoint
{
    public const int MaxBodyBytes = 8 * 1024;

    private static readonly RateLimitPolicy Limit = new("client-errors", 30, TimeSpan.FromMinutes(1));

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/client-errors", HandleAsync)
            .RequireRateLimit(Limit)
            .WithName("ReportClientError")
            .WithSummary("Receives an error that the browser could not handle.")
            .Produces(StatusCodes.Status204NoContent);

    private static async Task<IResult> HandleAsync(HttpContext context, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (!context.Request.HasJsonContentType())
        {
            return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "An error report is application/json");
        }

        var body = await BoundedBody.ReadAtMostAsync(context.Request.Body, MaxBodyBytes, cancellationToken);
        if (body is null)
        {
            return ApiResults.Failure(context, StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", "The report is above 8 KiB");
        }

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return ApiResults.InvalidJson(context);
        }

        if (ClientErrors.Read(root) is { } error)
        {
            Reported(loggers.CreateLogger("ShopCart.Browser.Errors"), error.Kind, error.Message, error.Page, error.Stack);
        }

        return Results.NoContent();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Browser error ({Kind}): {Text} on {Page}. Stack: {Stack}")]
    private static partial void Reported(ILogger logger, string kind, string text, string page, string stack);
}
