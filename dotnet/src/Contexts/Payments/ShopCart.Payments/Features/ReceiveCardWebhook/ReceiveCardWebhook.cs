using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Payments.Domain;
using ShopCart.Payments.Infrastructure.Cards;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments.Features.ReceiveCardWebhook;

/// <summary>
/// <c>POST /webhooks/{provider}</c>: quien llama es el proveedor, sin sesión, y la firma es lo único que lo identifica. Un 2xx le dice
/// que no reintente, así que solo se responde cuando el aviso quedó guardado.
/// </summary>
internal static partial class ReceiveCardWebhookEndpoint
{
    private const int MaxBody = 64 * 1024;

    private static readonly RateLimitPolicy Limit = new("card-webhook", 300, TimeSpan.FromMinutes(1));

    public static void Map(IEndpointRouteBuilder routes) =>
        routes.MapPost("/webhooks/{provider}", HandleAsync)
            .RequireRateLimit(Limit)
            .ExcludeFromDescription();

    private static async Task<IResult> HandleAsync(
        HttpContext context, string provider, IClock clock, ILoggerFactory logs, CancellationToken cancellationToken)
    {
        // El nombre de la ruta es el que guarda cada pago, sin distinguir mayúsculas
        var name = string.Equals(provider, CardSettings.Recurrente, StringComparison.OrdinalIgnoreCase) ? CardSettings.Recurrente : null;
        var webhook = name is null ? null : context.RequestServices.GetKeyedService<ICardWebhook>(name);
        if (webhook is not { Configured: true })
        {
            return ApiResults.NotFound(context, "Unknown webhook.");
        }

        var body = await ReadAsync(context.Request, cancellationToken);
        if (body is null)
        {
            return ApiResults.Failure(context, StatusCodes.Status413PayloadTooLarge, "PAYLOAD_TOO_LARGE", "The event is too large.");
        }

        var now = clock.UtcNow;
        var received = webhook.Read(context.Request.Headers, body, now);
        var log = logs.CreateLogger("ShopCart.Payments.Webhooks");
        if (!received.IsSuccess)
        {
            Refused(log, name!, received.Error.Code);
            var status = received.Error.Code == "INVALID_SIGNATURE" ? StatusCodes.Status401Unauthorized : StatusCodes.Status422UnprocessableEntity;
            return ApiResults.Failure(context, status, received.Error.Code, received.Error.Message);
        }

        var moment = now.UtcDateTime;
        moment = moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMillisecond));
        var result = await context.RequestServices.GetRequiredService<CardEventWriter>()
            .ApplyAsync(name!, received.Value, moment, cancellationToken);
        if (result is CardEventWriter.AmountMismatch or CardEventWriter.UnknownCheckout or ReviewRules.Orphan)
        {
            // El dinero puede haber entrado sin que ningún pedido lo recoja: alguien tiene que mirarlo
            NeedsAttention(log, name!, received.Value.MessageId, result);
        }

        return Results.Ok(new { result });
    }

    // La firma cubre los bytes tal como llegaron: se leen enteros, con un tope
    private static async Task<byte[]?> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > MaxBody)
            {
                return null;
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A {Provider} webhook was refused: {Code}")]
    private static partial void Refused(ILogger logger, string provider, string code);

    [LoggerMessage(Level = LogLevel.Error, Message = "The {Provider} webhook {MessageId} needs attention: {Result}")]
    private static partial void NeedsAttention(ILogger logger, string provider, string messageId, string result);
}
