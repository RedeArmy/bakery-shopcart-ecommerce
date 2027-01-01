// Textos y datos en español: no se revisan con el diccionario
// cspell:disable
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Host.Infrastructure.Mail;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La bandeja de salida (TD-41): lo pendiente se envía una vez, lo que falla se reintenta y sin correo se descarta.</summary>
[Trait("Category", "Database")]
public sealed class OutboxTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await database.ExecuteAsync("""
        DELETE FROM dbo.VW_Purge_Outbox;
        UPDATE dbo.Outbox SET SentAt = SYSUTCDATETIME() WHERE SentAt IS NULL;
        IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'jefe@avisos.test')
          INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'jefe@avisos.test', N'x', N'Jefe de avisos');
        """);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task<Dictionary<string, object?>> LastAsync() =>
        (await database.QueryAsync("SELECT TOP (1) * FROM dbo.Outbox ORDER BY IDOutbox DESC"))[0];

    private Task EnqueueAsync() => database.ExecuteAsync("INSERT INTO dbo.Outbox (Kind, Reference) VALUES (N'BankAccountChanged', 1)");

    [Fact]
    public async Task A_pending_notice_is_sent_once()
    {
        await EnqueueAsync();
        var mails = Directory.CreateTempSubdirectory("shopcart-mail-");

        await database.DeliverAsync(mails.FullName);
        await database.DeliverAsync(mails.FullName);

        var sent = mails.GetFiles().Select(file => File.ReadAllText(file.FullName)).Where(text => text.Contains("jefe@avisos.test", StringComparison.Ordinal));
        sent.ShouldHaveSingleItem();
        var row = await LastAsync();
        row["SentAt"].ShouldNotBeNull();
        row["LastError"].ShouldBeNull();
        mails.Delete(recursive: true);
    }

    [Fact]
    public async Task A_failed_one_waits_to_be_tried_again()
    {
        await EnqueueAsync();
        var blocked = Path.GetTempFileName();

        // Una carpeta que es un archivo: el envío falla
        await database.DeliverAsync(blocked);

        var row = await LastAsync();
        row["SentAt"].ShouldBeNull();
        row["Attempts"].ShouldBe(1);
        row["LastError"].ShouldNotBeNull();
        File.Delete(blocked);
    }

    [Fact]
    public async Task Without_mail_configured_it_is_discarded()
    {
        await EnqueueAsync();

        await database.DeliverAsync(null);

        var row = await LastAsync();
        row["SentAt"].ShouldNotBeNull();
        row["LastError"].ShouldBe("NotConfigured");
    }

    [Theory]
    [InlineData("MAIL_SMTP_HOST", "smtp.example.com", "*MAIL_FROM*")]
    [InlineData("MAIL_SMTP_USER", "shop", "*MAIL_SMTP_PASSWORD*")]
    [InlineData("MAIL_SMTP_PORT", "0", "*MAIL_SMTP_PORT*")]
    public async Task The_host_does_not_start_with_half_a_mail_configuration(string name, string value, string message)
    {
        var failure = await Should.ThrowAsync<InvalidOperationException>(() => FailedStart.RunAsync((name, value)));

        failure.Message.ShouldMatch(message.Replace("*", ".*", StringComparison.Ordinal));
    }
}

/// <summary>Ejecuta el trabajo que envía, con el correo escrito en una carpeta.</summary>
internal static class OutboxDelivery
{
    public static async Task DeliverAsync(this ShopCartDatabaseFixture database, string? folder)
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            if (folder is not null)
            {
                builder.UseSetting("MAIL_PICKUP_DIR", folder).UseSetting("MAIL_FROM", "tienda@avisos.test").UseSetting("APP_PUBLIC_URL", "https://tienda.test");
            }
        });
        await host.Services.GetRequiredService<OutboxDispatcher>().RunAsync(TestContext.Current.CancellationToken);
    }

    public static async Task AssertNoticeIsDeliveredAsync(this ShopCartDatabaseFixture database, int order, string subject)
    {
        await database.ExecuteAsync($"UPDATE dbo.Outbox SET SentAt = SYSUTCDATETIME() WHERE SentAt IS NULL AND NOT (Kind = N'OrderPlaced' AND Reference = {order})");
        var mails = Directory.CreateTempSubdirectory("shopcart-mail-");
        await database.DeliverAsync(mails.FullName);

        // El asunto viaja codificado: se comparan las palabras sin tildes ni espacios
        var texts = mails.GetFiles().Select(file => File.ReadAllText(file.FullName)).ToList();
        texts.ShouldContain(text => Decoded(text).Contains(subject, StringComparison.Ordinal));
        mails.Delete(recursive: true);
    }

    private static string Decoded(string message)
    {
        var line = message.Split('\n').First(text => text.StartsWith("Subject:", StringComparison.Ordinal));
        return line["Subject:".Length..].Trim();
    }
}
