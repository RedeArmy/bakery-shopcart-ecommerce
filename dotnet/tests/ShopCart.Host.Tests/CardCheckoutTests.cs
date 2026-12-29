using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Infrastructure.Cards;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// La tarjeta detrás de su interruptor y el cobro alojado (ADR-0042): apagada no se ofrece ni se cobra, y encendida cada pago tiene un
/// solo cobro, lo pida quien lo pida cuantas veces quiera. Recurrente se sustituye por un doble: las pruebas no salen a internet.
/// </summary>
[Trait("Category", "Database")]
public sealed class CardCheckoutTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    // cspell:disable
    private const string Cleanup = """
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'TAR-%';
        DELETE FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        """;

    private int _customer;
    private int _other;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        foreach (var name in new[] { "cliente", "otro" })
        {
            await database.ExecuteAsync($"""
                IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'{name}@tarjeta.test')
                  INSERT dbo.Users (IDRole, Email, PasswordHash, FullName, IsActive) VALUES (1, N'{name}@tarjeta.test', N'x', N'Tarjeta {name}', 1);
                """);
        }

        _customer = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@tarjeta.test'");
        _other = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'otro@tarjeta.test'");
    }

    public async ValueTask DisposeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("UPDATE dbo.PaymentMethods SET IsActive = 1 WHERE Kind = N'Card'");
    }

    [Fact]
    public async Task With_the_card_off_it_is_neither_offered_nor_charged()
    {
        using var host = Host();
        var order = await OrderAsync();

        (await OfferedKindsAsync(host)).ShouldNotContain("Card");
        var reply = await CheckoutAsync(host, order);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        reply.Code.ShouldBe("PAYMENT_METHOD_UNAVAILABLE");
        (await StoredAsync(order)).ShouldBe("-");
    }

    [Fact]
    public async Task With_the_card_on_the_payment_gets_one_checkout_that_is_kept()
    {
        using var host = Host(("Payments:Card:Enabled", "true"), ("Payments:Card:Provider", "Simulator"));
        var order = await OrderAsync();
        var payment = await PaymentAsync(order);

        (await OfferedKindsAsync(host)).ShouldContain("Card");
        var first = await CheckoutAsync(host, order);
        var second = await CheckoutAsync(host, order);

        first.Status.ShouldBe(HttpStatusCode.OK, first.Body?.ToJsonString());
        OpenApiContract.Load().Check("POST", $"/api/v1/orders/{order}/payment/checkout", 200, first.Body).ShouldBeEmpty();
        first.Body!["idPayment"]!.GetValue<int>().ShouldBe(payment);
        first.Body["checkoutUrl"]!.GetValue<string>().ShouldBe($"http://localhost:8080/orders/{order}/payment?checkout=sim_{payment}");
        second.Body!.ToJsonString().ShouldBe(first.Body.ToJsonString());
        (await StoredAsync(order)).ShouldBe($"Simulator sim_{payment}");
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.AuditLog WHERE Module = N'Payments' AND EntityName = N'Payment' AND EntityKey = N'{payment}'")).ShouldBe(1);
    }

    [Theory]
    [InlineData("UPDATE dbo.Payments SET IDPaymentStatus = 8 WHERE IDOrder = {0}", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION")]
    [InlineData("UPDATE dbo.Payments SET IDPaymentMethod = 2 WHERE IDOrder = {0}", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION")]
    [InlineData("UPDATE dbo.Payments SET ExpiresAt = DATEADD(SECOND, -1, SYSUTCDATETIME()) WHERE IDOrder = {0}", HttpStatusCode.Conflict, "RESERVATION_EXPIRED")]
    [InlineData("UPDATE dbo.PaymentMethods SET IsActive = 0 WHERE Kind = N'Card'", HttpStatusCode.UnprocessableEntity, "PAYMENT_METHOD_UNAVAILABLE")]
    public async Task Creates_nothing_when_the_payment_does_not_admit_it(string change, HttpStatusCode status, string code)
    {
        using var host = Host(("Payments:Card:Enabled", "true"), ("Payments:Card:Provider", "Simulator"));
        var order = await OrderAsync();
        await database.ExecuteAsync(string.Format(CultureInfo.InvariantCulture, change, order));

        var reply = await CheckoutAsync(host, order);

        reply.Status.ShouldBe(status, reply.Body?.ToJsonString());
        reply.Code.ShouldBe(code);
        (await StoredAsync(order)).ShouldBe("-");
    }

    [Fact]
    public async Task An_order_of_somebody_else_does_not_exist()
    {
        using var host = Host(("Payments:Card:Enabled", "true"), ("Payments:Card:Provider", "Simulator"));
        var order = await OrderAsync();

        var reply = await CheckoutAsync(host, order, _other);

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Asks_recurrente_for_the_order_total_with_a_key_that_repeats()
    {
        var provider = new FakeRecurrente();
        using var host = Recurrente(provider);
        var order = await OrderAsync();
        var payment = await PaymentAsync(order);

        provider.Status = HttpStatusCode.InternalServerError;
        var failed = await CheckoutAsync(host, order);
        provider.Status = HttpStatusCode.Created;
        var created = await CheckoutAsync(host, order);

        failed.Status.ShouldBe(HttpStatusCode.BadGateway);
        failed.Code.ShouldBe("PAYMENT_PROVIDER_UNAVAILABLE");
        created.Body!["checkoutUrl"]!.GetValue<string>().ShouldBe("https://app.recurrente.com/checkout-session/ch_1");
        (await StoredAsync(order)).ShouldBe("Recurrente ch_1");
        provider.Requests.Count.ShouldBe(2);
        var sent = provider.Requests[1];
        sent.Url.ShouldBe("https://app.recurrente.com/api/checkouts");
        sent.SecretKey.ShouldBe(TestKey);
        sent.IdempotencyKey.ShouldBe($"shopcart-payment-{payment}");
        provider.Requests[0].Body.ShouldBe(sent.Body);
        var body = JsonNode.Parse(sent.Body)!;
        body["items"]!.AsArray().Count.ShouldBe(1);
        body["items"]![0]!["amount_in_cents"]!.GetValue<long>().ShouldBe(17050);
        body["items"]![0]!["currency"]!.GetValue<string>().ShouldBe("GTQ");
        body["success_url"]!.GetValue<string>().ShouldBe($"http://localhost:8080/orders/{order}/payment");
        body["expires_at"]!.GetValue<string>().ShouldBe("2030-01-01T00:00:00.000Z");
    }

    // Al cliente se le redirige a la dirección que responda el proveedor
    [Theory]
    [InlineData("""{"id":"ch_1","checkout_url":"http://app.recurrente.com/checkout-session/ch_1"}""")]
    [InlineData("""{"id":"ch_1"}""")]
    [InlineData("<html></html>")]
    public async Task Refuses_an_answer_without_a_usable_checkout(string answer)
    {
        var provider = new FakeRecurrente { Answer = answer };
        using var host = Recurrente(provider);
        var order = await OrderAsync();

        var reply = await CheckoutAsync(host, order);

        reply.Status.ShouldBe(HttpStatusCode.BadGateway);
        (await StoredAsync(order)).ShouldBe("-");
    }

    [Fact]
    public async Task Two_requests_at_once_end_with_one_checkout()
    {
        using var host = Host(("Payments:Card:Enabled", "true"), ("Payments:Card:Provider", "Simulator"));
        var order = await OrderAsync();

        var replies = await Task.WhenAll(CheckoutAsync(host, order), CheckoutAsync(host, order));

        replies.Select(reply => reply.Status).ShouldAllBe(status => status == HttpStatusCode.OK);
        replies[0].Body!.ToJsonString().ShouldBe(replies[1].Body!.ToJsonString());
    }

    [Theory]
    [InlineData("yes", "Simulator", null, null)]
    [InlineData("true", null, null, null)]
    [InlineData("true", "Other", null, null)]
    [InlineData("true", "Recurrente", null, null)]
    [InlineData("true", "Recurrente", "sk_live_abc", null)]
    [InlineData("true", "Recurrente", "sk_test_abc", "http://example.com/api")]
    [InlineData("true", "Recurrente", "sk_test_abc", null)]
    [InlineData("false", null, null, null, "no-es-un-secreto")]
    public void Refuses_a_switch_that_is_on_without_a_complete_provider(string enabled, string? provider, string? key, string? url, string? webhook = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Payments:Card:Enabled"] = enabled,
            ["Payments:Card:Provider"] = provider,
            ["Payments:Card:Recurrente:SecretKey"] = key,
            ["Payments:Card:Recurrente:BaseUrl"] = url,
            ["Payments:Card:Recurrente:WebhookSecret"] = webhook,
        }).Build();

        Should.Throw<InvalidOperationException>(() => CardSettings.From(configuration));
    }

    [Fact]
    public void The_host_does_not_start_with_a_switch_that_is_on_without_a_provider()
    {
        using var host = Host(("Payments:Card:Enabled", "true"));

        Should.Throw<InvalidOperationException>(() => host.CreateClient());
    }

    [Theory]
    [InlineData("SELECT Provider, ExternalReference, ExternalPaymentUrl FROM dbo.Payments WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Payments SET Provider = N'a', ExternalReference = N'a', ExternalPaymentUrl = N'a' WHERE 1 = 0")]
    public async Task The_application_account_can_keep_the_checkout(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private static readonly string TestKey = string.Concat("sk_", "test_", "prueba");

    private static readonly string TestSecret = string.Concat("whsec_", Convert.ToBase64String(new byte[24]));

    private WebApplicationFactory<Program> Host(params (string Key, string Value)[] settings) =>
        new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host =>
        {
            foreach (var (key, value) in settings)
            {
                host.UseSetting(key, value);
            }
        });

    private WebApplicationFactory<Program> Recurrente(FakeRecurrente provider) =>
        Host(
                ("Payments:Card:Enabled", "true"), ("Payments:Card:Provider", "Recurrente"), ("Payments:Card:Recurrente:SecretKey", TestKey),
                ("Payments:Card:Recurrente:WebhookSecret", TestSecret))
            .WithWebHostBuilder(host => host.ConfigureTestServices(services =>
                services.AddHttpClient(CardSettings.Recurrente).ConfigurePrimaryHttpMessageHandler(() => provider)));

    private async Task<(HttpStatusCode Status, JsonNode? Body, string? Code)> CheckoutAsync(WebApplicationFactory<Program> host, int order, int? actor = null)
    {
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orders/{order}/payment/checkout");
        request.Headers.Authorization = new("Bearer", TestTokens.Sign("Customer", (actor ?? _customer).ToString(CultureInfo.InvariantCulture)));
        request.Headers.Add("Idempotency-Key", $"prueba-tar-{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (response.StatusCode, body, body?["error"]?["code"]?.GetValue<string>());
    }

    private async Task<IReadOnlyList<string>> OfferedKindsAsync(WebApplicationFactory<Program> host)
    {
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/checkout/payment-methods");
        request.Headers.Authorization = new("Bearer", TestTokens.Sign("Customer", _customer.ToString(CultureInfo.InvariantCulture)));
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, text);
        return [.. JsonNode.Parse(text)!["methods"]!.AsArray().Select(method => method!["kind"]!.GetValue<string>())];
    }

    private async Task<int> OrderAsync()
    {
        var number = $"TAR-{Guid.NewGuid():N}"[..20];
        await database.ExecuteAsync($"""
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat)
            VALUES (N'{number}', {_customer}, 1, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', '2030-05-01', 170.50, 0, 0, 170.50, 152.23, 18.27);
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
            VALUES (SCOPE_IDENTITY(), 1, 1, 170.50, N'{number}', '2030-01-01');
            """);
        return await NumberAsync($"SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'{number}'");
    }

    private Task<int> PaymentAsync(int order) => NumberAsync($"SELECT IDPayment FROM dbo.Payments WHERE IDOrder = {order}");

    private async Task<string> StoredAsync(int order)
    {
        var row = (await database.QueryAsync($"SELECT Value = ISNULL(CONCAT(Provider, N' ', ExternalReference), N'') FROM dbo.Payments WHERE IDOrder = {order}"))[0];
        var value = ((string)row["Value"]!).Trim();
        return value.Length == 0 ? "-" : value;
    }

    private async Task<int> NumberAsync(string query) => Convert.ToInt32((await database.QueryAsync($"SELECT Value = ({query})"))[0]["Value"], CultureInfo.InvariantCulture);

    private sealed record Sent(string Url, string SecretKey, string IdempotencyKey, string Body);

    private sealed class FakeRecurrente : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;

        public string Answer { get; set; } = """{"id":"ch_1","checkout_url":"https://app.recurrente.com/checkout-session/ch_1","status":"unpaid"}""";

        public List<Sent> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Sent(
                request.RequestUri!.AbsoluteUri,
                request.Headers.GetValues("X-SECRET-KEY").Single(),
                request.Headers.GetValues("Idempotency-Key").Single(),
                await request.Content!.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(Status) { Content = new StringContent(Answer, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
