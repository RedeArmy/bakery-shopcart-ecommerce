using System.Globalization;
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

    /// <summary>Cada cuánto se preguntan los cobros sin confirmar; nulo si no se hace.</summary>
    public TimeSpan? ReconcileEvery { get; private init; }

    /// <summary>Si el despliegue puede preguntar por un cobro de ese proveedor, esté o no encendida la tarjeta.</summary>
    public bool CanRead(string provider) => provider == Simulator || (provider == Recurrente && SecretKey.Length > 0);

    public static CardSettings From(IConfiguration configuration)
    {
        var enabled = configuration["Payments:Card:Enabled"];
        var offered = string.Equals(enabled, "true", StringComparison.OrdinalIgnoreCase);
        if (!offered && !string.IsNullOrWhiteSpace(enabled) && !string.Equals(enabled, "false", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Payments:Card:Enabled must be true or false.");
        }

        var provider = configuration["Payments:Card:Provider"];
        var recurrente = offered && string.Equals(provider, Recurrente, StringComparison.OrdinalIgnoreCase);
        if (offered && !recurrente && !string.Equals(provider, Simulator, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid($"Payments:Card:Provider must be {Recurrente} or {Simulator} when the card is enabled.");
        }

        // Las credenciales se leen también con la tarjeta apagada: los pagos ya abiertos se siguen consultando y confirmando
        var key = configuration["Payments:Card:Recurrente:SecretKey"] ?? string.Empty;
        // El adaptador todavía no se ha probado contra el proveedor: hasta entonces solo llaves de prueba
        if ((recurrente || key.Length > 0) && !key.StartsWith("sk_test_", StringComparison.Ordinal))
        {
            throw Invalid("Payments:Card:Recurrente:SecretKey must be a test key (sk_test_) until the adapter has been checked against the provider.");
        }

        var url = configuration["Payments:Card:Recurrente:BaseUrl"] is { Length: > 0 } custom ? custom : DefaultRecurrenteUrl.AbsoluteUri;
        if (!Uri.TryCreate(url.TrimEnd('/'), UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttps && !address.IsLoopback))
        {
            throw Invalid("Payments:Card:Recurrente:BaseUrl must be an https address.");
        }

        var webhookKey = WebhookKeyFrom(configuration["Payments:Card:Recurrente:WebhookSecret"]);
        // Sin el secreto no habría forma de creer el aviso de un cobro
        if (recurrente && webhookKey.Length == 0)
        {
            throw Invalid("Payments:Card:Recurrente:WebhookSecret is required when Recurrente is enabled.");
        }

        var shop = configuration["APP_PUBLIC_URL"] is { Length: > 0 } configured ? configured.TrimEnd('/') : "http://localhost:8080";
        var chosen = recurrente ? Recurrente : Simulator;
        return new CardSettings
        {
            Offered = offered,
            Provider = offered ? chosen : string.Empty,
            SecretKey = key,
            RecurrenteUrl = address,
            ShopUrl = shop,
            WebhookKey = webhookKey,
            ReconcileEvery = ReconcileFrom(configuration, offered || key.Length > 0),
        };
    }

    private static TimeSpan? ReconcileFrom(IConfiguration configuration, bool hasProvider)
    {
        var configured = configuration["Payments:Card:ReconcileSeconds"];
        var seconds = 300;
        if (!string.IsNullOrWhiteSpace(configured)
            && (!int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out seconds) || seconds is < 30 or > 3600))
        {
            throw Invalid("Payments:Card:ReconcileSeconds must be between 30 and 3600.");
        }

        var jobs = !string.Equals(configuration["JOBS_ENABLED"], "false", StringComparison.OrdinalIgnoreCase);
        return jobs && hasProvider ? TimeSpan.FromSeconds(seconds) : null;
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
