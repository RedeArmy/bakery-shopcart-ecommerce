// cspell:ignore Pedido
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// El checkout alojado de Recurrente (<c>POST /checkouts</c>): solo autentica <c>X-SECRET-KEY</c>. La llave de idempotencia sale del
/// pago, así que repetir la solicitud devuelve el mismo cobro durante 24 horas, más que cualquier ventana de pago.
/// </summary>
internal sealed class RecurrenteGateway(HttpClient http, CardSettings settings) : ICardGateway
{
    public async Task<Result<HostedCheckout>> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri($"{settings.RecurrenteUrl.AbsoluteUri.TrimEnd('/')}/checkouts"))
        {
            Content = JsonContent.Create(new Body(
                [new Item($"Pedido {request.OrderNumber}", request.AmountCents, "GTQ", "one_time", 1)],
                request.ReturnUrl.AbsoluteUri,
                request.ReturnUrl.AbsoluteUri,
                request.ExpiresAt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                new Dictionary<string, string>(StringComparer.Ordinal) { ["order_number"] = request.OrderNumber })),
        };
        message.Headers.Add("X-SECRET-KEY", settings.SecretKey);
        message.Headers.Add("Idempotency-Key", string.Create(CultureInfo.InvariantCulture, $"shopcart-payment-{request.PaymentId}"));

        try
        {
            using var response = await http.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return Failed(string.Create(CultureInfo.InvariantCulture, $"Recurrente answered {(int)response.StatusCode}."));
            }

            var created = await response.Content.ReadFromJsonAsync<Created>(cancellationToken);
            // Al cliente se le redirige a esa dirección: solo se acepta una segura
            if (created?.Id is not { Length: > 0 and <= 80 } id || created.CheckoutUrl is not { Length: <= 500 } url
                || !Uri.TryCreate(url, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
            {
                return Failed("Recurrente answered without a usable checkout.");
            }

            return Result.Success(new HostedCheckout(id, url));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Failed($"Recurrente could not be reached ({exception.GetType().Name}).");
        }
    }

    public async Task<Result<CheckoutState>> ReadCheckoutAsync(string reference, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Get, new Uri($"{settings.RecurrenteUrl.AbsoluteUri.TrimEnd('/')}/checkouts/{Uri.EscapeDataString(reference)}"));
        message.Headers.Add("X-SECRET-KEY", settings.SecretKey);

        try
        {
            using var response = await http.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return Unread(string.Create(CultureInfo.InvariantCulture, $"Recurrente answered {(int)response.StatusCode}."));
            }

            var found = await response.Content.ReadFromJsonAsync<Found>(cancellationToken);
            // Sin estado, o pagado sin decir cuánto, no se puede decidir nada
            return found?.Status is not { Length: > 0 } status || (status == "paid" && found.TotalInCents is not > 0)
                ? Unread("Recurrente answered without a usable state.")
                : Result.Success(new CheckoutState(status == "paid", found.TotalInCents ?? 0, found.Currency));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return Unread($"Recurrente could not be reached ({exception.GetType().Name}).");
        }
    }

    private static Result<CheckoutState> Unread(string reason) => Result.Failure<CheckoutState>(new DomainError("PAYMENT_PROVIDER_UNAVAILABLE", reason));

    private static Result<HostedCheckout> Failed(string reason) => Result.Failure<HostedCheckout>(new DomainError("PAYMENT_PROVIDER_UNAVAILABLE", reason));

    private sealed record Body(
        [property: JsonPropertyName("items")] IReadOnlyList<Item> Items,
        [property: JsonPropertyName("success_url")] string SuccessUrl,
        [property: JsonPropertyName("cancel_url")] string CancelUrl,
        [property: JsonPropertyName("expires_at")] string ExpiresAt,
        [property: JsonPropertyName("metadata")] IReadOnlyDictionary<string, string> Metadata);

    private sealed record Item(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("amount_in_cents")] long AmountInCents,
        [property: JsonPropertyName("currency")] string Currency,
        [property: JsonPropertyName("charge_type")] string ChargeType,
        [property: JsonPropertyName("quantity")] int Quantity);

    private sealed record Found(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("total_in_cents")] long? TotalInCents,
        [property: JsonPropertyName("currency")] string? Currency);

    private sealed record Created(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("checkout_url")] string? CheckoutUrl);
}
