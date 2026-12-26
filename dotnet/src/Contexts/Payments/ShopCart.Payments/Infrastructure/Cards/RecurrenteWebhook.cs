// cspell:ignore HMACSHA
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// Los avisos de Recurrente, firmados con Svix: HMAC-SHA256 sobre <c>id.timestamp.cuerpo</c> tal como llegó, con el secreto del
/// destino. Solo se atiende la familia <c>intent.*</c>.
/// </summary>
internal sealed class RecurrenteWebhook(CardSettings settings) : ICardWebhook
{
    public static readonly DomainError BadSignature = new("INVALID_SIGNATURE", "The signature of the webhook is not valid.");
    public static readonly DomainError Unreadable = new("UNREADABLE_EVENT", "The event does not have the expected fields.");

    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public bool Configured => settings.WebhookKey.Count > 0;

    public Result<CardEvent> Read(IHeaderDictionary headers, byte[] body, DateTimeOffset now)
    {
        var id = headers["svix-id"].ToString();
        var timestamp = headers["svix-timestamp"].ToString();
        if (id.Length is 0 or > 100 || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs((double)now.ToUnixTimeSeconds() - seconds) > Tolerance.TotalSeconds
            || !IsSigned(headers["svix-signature"].ToString(), id, timestamp, body))
        {
            return Result.Failure<CardEvent>(BadSignature);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (Text(root, "event_type") is not { Length: > 0 and <= 60 } type)
            {
                return Result.Failure<CardEvent>(Unreadable);
            }

            var kind = type switch
            {
                "intent.succeeded" => CardEventKind.Succeeded,
                "intent.failed" => CardEventKind.Failed,
                _ => CardEventKind.Other,
            };
            var reference = Member(root, "checkout") is { } checkout ? Text(checkout, "id") : null;
            var amount = Number(root, "amount_in_cents");

            // Un cobro sin saber de qué pedido o por cuánto no se puede dar por atendido: que el proveedor lo reintente
            if (kind == CardEventKind.Succeeded && (reference is null || amount is not > 0))
            {
                return Result.Failure<CardEvent>(Unreadable);
            }

            var fee = Member(root, "details") is { } details ? Number(details, "fee") : null;
            return Result.Success(new CardEvent(id, type, kind, reference, amount, Text(root, "currency"), fee));
        }
        catch (JsonException)
        {
            return Result.Failure<CardEvent>(Unreadable);
        }
    }

    // La cabecera puede traer varias firmas separadas por espacios (mientras se rota el secreto); basta con que una coincida
    private bool IsSigned(string header, string id, string timestamp, byte[] body)
    {
        byte[] content = [.. Encoding.UTF8.GetBytes($"{id}.{timestamp}."), .. body];
        var expected = HMACSHA256.HashData(settings.WebhookKey.ToArray(), content);
        var signature = new byte[HMACSHA256.HashSizeInBytes];
        return header.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(candidate =>
            candidate.StartsWith("v1,", StringComparison.Ordinal)
            && Convert.TryFromBase64String(candidate[3..], signature, out var written) && written == signature.Length
            && CryptographicOperations.FixedTimeEquals(signature, expected));
    }

    private static JsonElement? Member(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : null;

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static long? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var number)
            ? number
            : null;
}
