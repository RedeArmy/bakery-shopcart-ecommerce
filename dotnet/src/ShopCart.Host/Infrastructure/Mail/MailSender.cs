using System.Net;
using System.Net.Mail;
using System.Text;

namespace ShopCart.Host.Infrastructure.Mail;

internal sealed record Mail(string To, string Subject, string Body);

internal interface IMailSender
{
    Task SendAsync(Mail mail, CancellationToken cancellationToken);
}

/// <summary>SMTP con STARTTLS, que ofrece cualquier proveedor; con <c>MAIL_PICKUP_DIR</c> escribe archivos en su lugar.</summary>
internal sealed class SmtpMailSender(MailSettings settings) : IMailSender
{
    public async Task SendAsync(Mail mail, CancellationToken cancellationToken)
    {
        using var message = new MailMessage(settings.From, mail.To, mail.Subject, mail.Body)
        {
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
        };
        using var client = settings.PickupDirectory is { } directory ? ToFolder(directory) : ToServer();
        await client.SendMailAsync(message, cancellationToken);
    }

    private static SmtpClient ToFolder(string directory)
    {
        Directory.CreateDirectory(directory);
        // Escribir en una carpeta no usa la red, y SmtpClient no admite cifrado en este modo
#pragma warning disable S5332
        return new SmtpClient { DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory, PickupDirectoryLocation = Path.GetFullPath(directory) };
#pragma warning restore S5332
    }

    private SmtpClient ToServer()
    {
        var client = new SmtpClient(settings.Host, settings.Port) { EnableSsl = true, Timeout = 30_000 };
        if (settings.User is not null)
        {
            client.Credentials = new NetworkCredential(settings.User, settings.Password);
        }

        return client;
    }
}
