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

    /// <summary>La clave con la que Recurrente firma sus avisos. Se lee también con la tarjeta apagada: los pagos abiertos siguen.</summary>
    public IReadOnlyList<byte> WebhookKey { get; private init; } = [];

    public Uri RecurrenteUrl { get; private init; } = DefaultRecurrenteUrl;

    /// <summary>La dirección de la tienda, a la que el proveedor devuelve a quien paga.</summary>
    public string ShopUrl { get; private init; } = string.Empty;

    public static CardSettings From(IConfiguration configuration)
    {
        var webhookKey = WebhookKeyFrom(configuration["Payments:Card:Recurrente:WebhookSecret"]);
        var enabled = configuration["Payments:Card:Enabled"];
        if (string.IsNullOrWhiteSpace(enabled) || string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase))
        {
            return new CardSettings { WebhookKey = webhookKey };
        }

        if (!string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Payments:Card:Enabled must be true or false.");
        }

        var shop = configuration["APP_PUBLIC_URL"] is { Length: > 0 } configured ? configured.TrimEnd('/') : "http://localhost:8080";
        var provider = configuration["Payments:Card:Provider"];
        if (string.Equals(provider, Simulator, StringComparison.OrdinalIgnoreCase))
        {
            return new CardSettings { Offered = true, Provider = Simulator, ShopUrl = shop, WebhookKey = webhookKey };
        }

        if (!string.Equals(provider, Recurrente, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid($"Payments:Card:Provider must be {Recurrente} or {Simulator} when the card is enabled.");
        }

        // El adaptador todavía no se ha probado contra el proveedor: hasta entonces solo llaves de prueba
        var key = configuration["Payments:Card:Recurrente:SecretKey"];
        if (key is null || !key.StartsWith("sk_test_", StringComparison.Ordinal))
        {
            throw Invalid("Payments:Card:Recurrente:SecretKey must be a test key (sk_test_) until the adapter has been checked against the provider.");
        }

        var url = configuration["Payments:Card:Recurrente:BaseUrl"] is { Length: > 0 } custom ? custom : DefaultRecurrenteUrl.AbsoluteUri;
        if (!Uri.TryCreate(url.TrimEnd('/'), UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback))
        {
            throw Invalid("Payments:Card:Recurrente:BaseUrl must be an https address.");
        }

        // Sin el secreto no habría forma de creer el aviso de un cobro
        if (webhookKey.Length == 0)
        {
            throw Invalid("Payments:Card:Recurrente:WebhookSecret is required when Recurrente is enabled.");
        }

        return new CardSettings
        {
            Offered = true,
            Provider = Recurrente,
            SecretKey = key,
            RecurrenteUrl = address,
            ShopUrl = shop,
            WebhookKey = webhookKey,
        };
    }

    private static byte[] WebhookKeyFrom(string? secret)
    {
        const string Prefix = "whsec_";
        if (string.IsNullOrWhiteSpace(secret))
        {
            return [];
        }

        var key = new byte[secret.Length];
        return secret.StartsWith(Prefix, StringComparison.Ordinal) && Convert.TryFromBase64String(secret[Prefix.Length..], key, out var length) && length > 0
            ? key[..length]
            : throw Invalid("Payments:Card:Recurrente:WebhookSecret must be a whsec_ secret.");
    }

    private static InvalidOperationException Invalid(string message) => new(message);
}
