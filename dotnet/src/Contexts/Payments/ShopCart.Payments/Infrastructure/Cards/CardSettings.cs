using Microsoft.Extensions.Configuration;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// El interruptor de la tarjeta (ADR-0042): apagado salvo que el despliegue lo encienda. Encendido exige un proveedor con sus
/// credenciales completas, y si faltan el host no arranca.
/// </summary>
internal sealed class CardSettings : ICardAvailability
{
    public const string Recurrente = "Recurrente";
    public const string Simulator = "Simulator";

    private static readonly Uri DefaultRecurrenteUrl = new UriBuilder(Uri.UriSchemeHttps, "app.recurrente.com") { Path = "api" }.Uri;

    private CardSettings()
    {
    }

    public bool Offered { get; private init; }

    public string Provider { get; private init; } = string.Empty;

    public string SecretKey { get; private init; } = string.Empty;

    public Uri RecurrenteUrl { get; private init; } = DefaultRecurrenteUrl;

    /// <summary>La dirección de la tienda, a la que el proveedor devuelve a quien paga.</summary>
    public string ShopUrl { get; private init; } = string.Empty;

    public static CardSettings From(IConfiguration configuration)
    {
        var enabled = configuration["Payments:Card:Enabled"];
        if (string.IsNullOrWhiteSpace(enabled) || string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase))
        {
            return new CardSettings();
        }

        if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Payments:Card:Enabled must be true or false.");
        }

        var shop = configuration["APP_PUBLIC_URL"] is { Length: > 0 } configured ? configured.TrimEnd('/') : "http://localhost:8080";
        var provider = configuration["Payments:Card:Provider"];
        if (string.Equals(provider, Simulator, StringComparison.OrdinalIgnoreCase))
        {
            return new CardSettings { Offered = true, Provider = Simulator, ShopUrl = shop };
        }

        if (!string.Equals(provider, Recurrente, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid($"Payments:Card:Provider must be {Recurrente} or {Simulator} when the card is enabled.");
        }

        // Todavía no hay webhook que confirme un cobro: con una llave real el dinero entraría sin que el pedido lo supiera
        var key = configuration["Payments:Card:Recurrente:SecretKey"];
        if (key is null || !key.StartsWith("sk_test_", StringComparison.Ordinal))
        {
            throw Invalid("Payments:Card:Recurrente:SecretKey must be a test key (sk_test_) until payments can be confirmed.");
        }

        var url = configuration["Payments:Card:Recurrente:BaseUrl"] is { Length: > 0 } custom ? custom : DefaultRecurrenteUrl.AbsoluteUri;
        if (!Uri.TryCreate(url.TrimEnd('/'), UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback))
        {
            throw Invalid("Payments:Card:Recurrente:BaseUrl must be an https address.");
        }

        return new CardSettings { Offered = true, Provider = Recurrente, SecretKey = key, RecurrenteUrl = address, ShopUrl = shop };
    }

    private static InvalidOperationException Invalid(string message) => new(message);
}
