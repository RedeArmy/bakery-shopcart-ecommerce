using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Platform.Features.ReportCspViolation;

/// <summary>
/// <c>POST /api/v1/platform/csp-reports</c>: el destino de los informes de la Content-Security-Policy. La ruta es pública (el navegador no
/// envía credenciales a un informe), así que se limita por dirección y por tamaño, y solo deja una línea de registro por infracción.
/// </summary>
internal static class ReportCspViolationEndpoint
{
    public const int MaxBodyBytes = 16 * 1024;

    private static readonly RateLimitPolicy Limit = new("csp-reports", 60, TimeSpan.FromMinutes(1));

    private static readonly string[] MediaTypes = ["application/csp-report", "application/reports+json", "application/json"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapPost("/csp-reports", HandleAsync)
            .RequireRateLimit(Limit)
            .WithName("ReportCspViolation")
            .WithSummary("Receives the violation reports of the Content-Security-Policy.")
            .Produces(StatusCodes.Status204NoContent);

    private static async Task<IResult> HandleAsync(HttpContext context, ILoggerFactory loggers, CancellationToken cancellationToken)
    {
        if (!MediaTypes.Contains(MediaTypeOf(context.Request.ContentType)))
        {
            return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "A CSP report is application/csp-report or application/reports+json");
        }

        var body = await ReadAtMostAsync(context.Request.Body, MaxBodyBytes, cancellationToken);
        if (body is null)
        {
            return ApiResults.Failure(context, StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", "The report is above 16 KiB");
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

        var logger = loggers.CreateLogger("ShopCart.Security.CspReports");
        foreach (var violation in CspViolations.Read(root))
        {
            logger.LogWarning(
                "CSP violation ({Disposition}): {Directive} blocked {Blocked} on {Document} from {Source}",
                violation.Disposition,
                violation.Directive,
                violation.Blocked,
                violation.Document,
                violation.Source);
        }

        return Results.NoContent();
    }

    private static string MediaTypeOf(string? contentType) => contentType?.Split(';', 2)[0].Trim().ToLowerInvariant() ?? string.Empty;

    /// <summary>Lee el cuerpo hasta el máximo; devuelve null si lo pasa, sin haber guardado más de lo permitido.</summary>
    private static async Task<byte[]?> ReadAtMostAsync(Stream stream, int maximum, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > maximum)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }
}
