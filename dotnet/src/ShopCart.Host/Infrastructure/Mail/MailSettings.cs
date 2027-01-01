namespace ShopCart.Host.Infrastructure.Mail;

/// <summary>
/// Por dónde sale el correo: un servidor SMTP cualquiera o, en desarrollo, una carpeta donde cada mensaje queda como archivo. Sin
/// ninguno de los dos los avisos se descartan. Configurado a medias el host no arranca.
/// </summary>
internal sealed record MailSettings(string? Host, int Port, string? User, string? Password, string From, string? PickupDirectory, string ShopUrl)
{
    public bool Enabled => Host is not null || PickupDirectory is not null;

    public static MailSettings Read(IConfiguration configuration)
    {
        static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var host = Text(configuration["MAIL_SMTP_HOST"]);
        var pickup = Text(configuration["MAIL_PICKUP_DIR"]);
        var user = Text(configuration["MAIL_SMTP_USER"]);
        var password = Text(configuration["MAIL_SMTP_PASSWORD"]);
        var from = Text(configuration["MAIL_FROM"]);
        if ((host is not null || pickup is not null) && from is null)
        {
            throw new InvalidOperationException("Mail is configured without a sender; set MAIL_FROM.");
        }

        if ((user is null) != (password is null))
        {
            throw new InvalidOperationException("Set both MAIL_SMTP_USER and MAIL_SMTP_PASSWORD, or neither.");
        }

        var port = Text(configuration["MAIL_SMTP_PORT"]);
        var number = 587;
        if (port is not null && (!int.TryParse(port, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number) || number is < 1 or > 65535))
        {
            throw new InvalidOperationException("MAIL_SMTP_PORT must be a port number.");
        }

        var shop = Text(configuration["APP_PUBLIC_URL"]);
        if ((host is not null || pickup is not null) && shop is null)
        {
            throw new InvalidOperationException("Mail links need the address of the shop; set APP_PUBLIC_URL.");
        }

        return new MailSettings(host, number, user, password, from ?? string.Empty, pickup, shop?.TrimEnd('/') ?? string.Empty);
    }
}
