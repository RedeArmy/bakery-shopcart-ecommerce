// cspell:ignore HMACSHA prueba
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Infrastructure.Cards;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// El aviso firmado de Recurrente (ADR-0042) sobre los mismos pedidos gemelos: confirma con las reglas de
/// <c>SP_Payments_ConfirmPayment</c>, una sola vez, y solo si la firma es suya. La tarjeta está apagada en el host: los pagos ya
/// abiertos se siguen confirmando.
/// </summary>
public sealed partial class PaymentReviewTests
{
    private const string Card = "Card";

    private static readonly byte[] WebhookKey = RandomNumberGenerator.GetBytes(24);

    [Theory]
    [InlineData(null)]
    [InlineData(595L)]
    public async Task A_successful_charge_leaves_what_the_procedure_leaves(long? fee)
    {
        using var host = WebhookHost();
        var subject = await CardOrderAsync();
        var twin = await CardOrderAsync();
        var start = await StockAsync();

        var reply = await DeliverAsync(host, Event("intent.succeeded", subject.Payment, 17000, fee));
        var middle = await StockAsync();
        await database.ExecuteAsync($"""
            EXEC dbo.SP_Payments_ConfirmPayment @IDPayment = {twin.Payment}, @ReceivedAmount = 170.00, @Source = N'Webhook',
                 @ProviderFee = {(fee is null ? "NULL" : (fee.Value / 100m).ToString(CultureInfo.InvariantCulture))};
            """);
        var end = await StockAsync();

        reply.ShouldBe((HttpStatusCode.OK, "Approved"));
        (await SnapshotAsync(subject)).ShouldBe(await SnapshotAsync(twin));
        (await NumberAsync($"SELECT ISNULL(ProviderFee, 0) * 100 FROM dbo.Payments WHERE IDPayment = {subject.Payment}")).ShouldBe((int)(fee ?? 0));
        (middle.OnHand - start.OnHand).ShouldBe(end.OnHand - middle.OnHand);
    }

    [Fact]
    public async Task The_same_charge_is_applied_once()
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        var message = Guid.NewGuid().ToString("N");

        var first = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, 595), message);
        var repeated = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, 595), message);
        var another = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, 595));

        first.ShouldBe((HttpStatusCode.OK, "Approved"));
        repeated.ShouldBe((HttpStatusCode.OK, "Duplicate"));
        another.ShouldBe((HttpStatusCode.OK, "AlreadyApproved"));
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment}")).ShouldBe(2);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.ReceivedWebhooks WHERE MessageId = N'{message}' AND Result = N'Approved'")).ShouldBe(1);
    }

    [Fact]
    public async Task Two_deliveries_at_once_approve_once()
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        var message = Guid.NewGuid().ToString("N");
        var body = Event("intent.succeeded", order.Payment, 17000, null);

        var replies = await Task.WhenAll(DeliverAsync(host, body, message), DeliverAsync(host, body, message));

        replies.Select(reply => reply.Result).Order(StringComparer.Ordinal).ShouldBe(["Approved", "Duplicate"]);
    }

    [Theory]
    [InlineData("UPDATE dbo.Orders SET IDOrderStatus = 6 WHERE IDOrder = {0}")]
    [InlineData("UPDATE dbo.Payments SET IDPaymentStatus = 6 WHERE IDOrder = {0}")]
    [InlineData("UPDATE dbo.Reservations SET Status = N'Released' WHERE IDOrder = {0}")]
    public async Task Money_that_arrives_too_late_becomes_one_pending_refund(string change)
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        await database.ExecuteAsync(string.Format(CultureInfo.InvariantCulture, change, order.Id));
        var stock = await StockAsync();

        var first = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, null));
        var second = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, null));

        first.ShouldBe((HttpStatusCode.OK, "Orphan"));
        second.ShouldBe((HttpStatusCode.OK, "Orphan"));
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Refunds WHERE IDPayment = {order.Payment} AND Amount = 170.00 AND Status = N'Pending'")).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDOrder = {order.Id}")).ShouldBe(0);
        (await StockAsync()).ShouldBe(stock);
    }

    // El mismo cobro visto por las dos vías: la que informa el importe esperado ya no lo puede aprobar
    [Theory]
    [InlineData(16999L)]
    [InlineData(20000L)]
    public async Task A_charge_of_another_amount_opens_one_refund_and_never_pays_the_order(long amount)
    {
        var order = await CardOrderAsync();
        using var host = CheckingHost(new Checkouts { [$"ch_{order.Payment}"] = ("paid", 17000) });

        var first = await DeliverAsync(host, Event("intent.succeeded", order.Payment, amount, null));
        var expected = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, null));
        var returned = await VerifyAsync(host, order.Id);
        await database.ExecuteAsync($"UPDATE dbo.Refunds SET Status = N'Failed' WHERE IDPayment = {order.Payment}");
        await host.Services.GetRequiredService<CardReconciliation>().RunAsync(TestContext.Current.CancellationToken);
        var retried = await VerifyAsync(host, order.Id);

        new[] { first.Result, expected.Result, returned.Outcome, retried.Outcome }.ShouldAllBe(result => result == "AmountMismatch");
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {order.Payment}")).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Refunds WHERE IDPayment = {order.Payment}")).ShouldBe(1);
        (await NumberAsync($"SELECT Amount * 100 FROM dbo.Refunds WHERE IDPayment = {order.Payment}")).ShouldBe((int)amount);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts WHERE [Check] = N'RefundsExceedPayment' AND EntityKey = N'{order.Payment}'")).ShouldBe(0);
    }

    // El libro anota como cobro lo recibido, no el total del pedido, y la devolución lo deja en cero
    [Fact]
    public async Task Returning_a_charge_of_another_amount_balances_the_ledger()
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        await DeliverAsync(host, Event("intent.succeeded", order.Payment, 16999, null));

        var reply = await MarkAsync(
            await NumberAsync($"SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = {order.Payment}"), "Processed", "TRF-5");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await NumberAsync($"SELECT SUM(Amount) * 100 FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment} AND Type = N'Charge'")).ShouldBe(16999);
        (await NumberAsync($"SELECT SUM(Amount) * 100 FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment}")).ShouldBe(0);
    }

    [Fact]
    public async Task Another_amount_on_a_paid_order_is_only_reported()
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, null));
        var before = await SnapshotAsync(order);

        var reply = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 16999, null));

        reply.ShouldBe((HttpStatusCode.OK, "AmountMismatch"));
        (await SnapshotAsync(order)).ShouldBe(before);
    }

    [Theory]
    [InlineData("intent.succeeded", 17000L, "USD", "AmountMismatch")]
    [InlineData("intent.failed", 17000L, "GTQ", "Failed")]
    [InlineData("intent.pending", 17000L, "GTQ", "Ignored")]
    public async Task Changes_nothing_when_there_is_nothing_to_confirm(string type, long amount, string currency, string result)
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();
        var before = await SnapshotAsync(order);

        var reply = await DeliverAsync(host, Event(type, order.Payment, amount, null, currency));

        reply.ShouldBe((HttpStatusCode.OK, result));
        (await SnapshotAsync(order)).ShouldBe(before);
    }

    [Fact]
    public async Task A_checkout_of_nobody_is_kept_for_review_without_the_personal_data()
    {
        using var host = WebhookHost();
        var message = Guid.NewGuid().ToString("N");

        var reply = await DeliverAsync(host, Event("intent.succeeded", 999999, 17000, null), message);

        reply.ShouldBe((HttpStatusCode.OK, "UnknownCheckout"));
        var stored = (string)(await database.QueryAsync($"SELECT Payload FROM dbo.ReceivedWebhooks WHERE MessageId = N'{message}'"))[0]["Payload"]!;
        stored.ShouldContain("ch_999999");
        stored.ShouldNotContain("persona@correo.test");
    }

    [Theory]
    [InlineData(0, true, HttpStatusCode.OK)]
    [InlineData(-270, true, HttpStatusCode.OK)]
    [InlineData(-330, true, HttpStatusCode.Unauthorized)]
    [InlineData(330, true, HttpStatusCode.Unauthorized)]
    [InlineData(0, false, HttpStatusCode.Unauthorized)]
    public async Task Believes_only_a_recent_signature_of_the_provider(int seconds, bool genuine, HttpStatusCode expected)
    {
        using var host = WebhookHost();
        var order = await CardOrderAsync();

        var reply = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, null), age: seconds, key: genuine ? WebhookKey : new byte[24]);

        reply.Status.ShouldBe(expected);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {order.Payment}")).ShouldBe(expected == HttpStatusCode.OK ? 3 : 1);
    }

    [Theory]
    [InlineData("""{"event_type":"intent.succeeded","amount_in_cents":17000}""")]
    [InlineData("""{"data":{}}""")]
    [InlineData("nada")]
    public async Task An_event_it_cannot_read_is_left_for_the_provider_to_retry(string body)
    {
        using var host = WebhookHost();
        var message = Guid.NewGuid().ToString("N");

        var reply = await DeliverAsync(host, body, message);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.ReceivedWebhooks WHERE MessageId = N'{message}'")).ShouldBe(0);
    }

    [Fact]
    public async Task Without_the_secret_the_route_does_not_exist()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);

        var reply = await DeliverAsync(host, Event("intent.succeeded", 1, 17000, null));

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
    }

    // Lo que escribe el aviso con la cuenta de la aplicación: sin las concesiones de V0066 fallaría
    [Theory]
    [InlineData("INSERT dbo.ReceivedWebhooks (Provider, MessageId, EventType, Payload) SELECT N'Recurrente', N'a', N'a', N'{}' WHERE 1 = 0")]
    [InlineData("UPDATE dbo.ReceivedWebhooks SET Result = N'a' WHERE IDReceivedWebhook = 0")]
    [InlineData("UPDATE dbo.Payments SET ProviderFee = 1 WHERE 1 = 0")]
    [InlineData("SELECT 1 FROM dbo.Refunds WHERE IDPayment = 0 AND IDReturn IS NULL AND Status = N'Pending'")]
    public async Task The_application_account_can_apply_a_webhook(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private async Task<(int Id, int Payment)> CardOrderAsync()
    {
        var order = await OrderAsync(Card, null);
        await database.ExecuteAsync($"UPDATE dbo.Payments SET Provider = N'Recurrente', ExternalReference = N'ch_{order.Payment}' WHERE IDPayment = {order.Payment}");
        return order;
    }

    private static string Event(string type, int payment, long amount, long? fee, string currency = "GTQ") => new JsonObject
    {
        ["event_type"] = type,
        ["id"] = "in_prueba",
        ["amount_in_cents"] = amount,
        ["currency"] = currency,
        ["checkout"] = new JsonObject { ["id"] = $"ch_{payment}" },
        ["customer"] = new JsonObject { ["email"] = "persona@correo.test" },
        ["details"] = new JsonObject { ["fee"] = fee },
    }.ToJsonString();

    private WebApplicationFactory<Program> WebhookHost() =>
        new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host =>
            host.UseSetting("Payments:Card:Recurrente:WebhookSecret", string.Concat("whsec_", Convert.ToBase64String(WebhookKey))));

    private static async Task<(HttpStatusCode Status, string? Result)> DeliverAsync(
        WebApplicationFactory<Program> host, string body, string? message = null, int age = 0, byte[]? key = null)
    {
        message ??= Guid.NewGuid().ToString("N");
        // El host arranca con el primer cliente: la hora del aviso se toma después para que su antigüedad sea la pedida
        using var client = host.CreateClient();
        var timestamp = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + age).ToString(CultureInfo.InvariantCulture);
        var signature = Convert.ToBase64String(HMACSHA256.HashData(key ?? WebhookKey, Encoding.UTF8.GetBytes($"{message}.{timestamp}.{body}")));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/recurrente")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("svix-id", message);
        request.Headers.Add("svix-timestamp", timestamp);
        // Con otra firma delante, como mientras el proveedor rota el secreto
        request.Headers.Add("svix-signature", $"v1,AAAA v1,{signature}");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, response.IsSuccessStatusCode ? JsonNode.Parse(text)!["result"]!.GetValue<string>() : null);
    }
}
