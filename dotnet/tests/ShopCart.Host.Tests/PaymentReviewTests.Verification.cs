// cspell:ignore prueba
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Infrastructure.Cards;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// La verificación al volver de pagar y la conciliación: las dos preguntan al proveedor y confirman solo lo que él da por pagado. Las
/// dos funcionan con la tarjeta apagada y las credenciales puestas.
/// </summary>
public sealed partial class PaymentReviewTests
{
    [Fact]
    public async Task Coming_back_confirms_what_the_provider_says_is_paid()
    {
        var order = await CardOrderAsync();
        var provider = new Checkouts { [$"ch_{order.Payment}"] = ("paid", 17000) };
        using var host = CheckingHost(provider);

        var first = await VerifyAsync(host, order.Id);
        var second = await VerifyAsync(host, order.Id);

        first.ShouldBe((HttpStatusCode.OK, "Approved"));
        second.ShouldBe((HttpStatusCode.OK, "AlreadyApproved"));
        provider.Asked.ShouldBe(1);
        (await NumberAsync($"SELECT IDOrderStatus FROM dbo.Orders WHERE IDOrder = {order.Id}")).ShouldBe(2);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.PaymentStatusHistory WHERE IDPayment = {order.Payment} AND Source = 'Customer' AND IDUser = {_customer}")).ShouldBe(1);
    }

    [Theory]
    [InlineData("unpaid", 17000, HttpStatusCode.OK, "NotPaid")]
    [InlineData("payment_in_progress", 17000, HttpStatusCode.OK, "NotPaid")]
    [InlineData("paid", 100, HttpStatusCode.OK, "AmountMismatch")]
    [InlineData("paid", 0, HttpStatusCode.BadGateway, null)]
    [InlineData(null, 0, HttpStatusCode.BadGateway, null)]
    public async Task Coming_back_changes_nothing_without_a_matching_charge(string? status, long amount, HttpStatusCode expected, string? outcome)
    {
        var order = await CardOrderAsync();
        var before = await SnapshotAsync(order);
        var provider = new Checkouts();
        if (status is not null)
        {
            provider[$"ch_{order.Payment}"] = (status, amount);
        }

        using var host = CheckingHost(provider);
        var reply = await VerifyAsync(host, order.Id);

        reply.ShouldBe((expected, outcome));
        (await SnapshotAsync(order)).ShouldBe(before);
    }

    [Fact]
    public async Task Only_the_owner_can_ask_and_only_for_a_card_checkout()
    {
        var card = await CardOrderAsync();
        var deposit = await OrderAsync(Deposit, null);
        using var host = CheckingHost(new Checkouts());

        (await VerifyAsync(host, card.Id, actor: _operator)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await VerifyAsync(host, deposit.Id)).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task The_fee_arrives_later_with_the_webhook()
    {
        var order = await CardOrderAsync();
        using var host = CheckingHost(new Checkouts { [$"ch_{order.Payment}"] = ("paid", 17000) });
        await VerifyAsync(host, order.Id);

        var first = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, 595));
        var second = await DeliverAsync(host, Event("intent.succeeded", order.Payment, 17000, 595));

        first.ShouldBe((HttpStatusCode.OK, "AlreadyApproved"));
        second.ShouldBe((HttpStatusCode.OK, "AlreadyApproved"));
        (await NumberAsync($"SELECT ProviderFee * 100 FROM dbo.Payments WHERE IDPayment = {order.Payment}")).ShouldBe(595);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment} AND Type = 'Fee' AND Amount = -5.95")).ShouldBe(1);
    }

    [Fact]
    public async Task Reconciliation_confirms_paid_charges_and_refunds_the_late_ones_once()
    {
        var paid = await CardOrderAsync();
        var late = await CardOrderAsync();
        var unpaid = await CardOrderAsync();
        await database.ExecuteAsync($"UPDATE dbo.Orders SET IDOrderStatus = 6 WHERE IDOrder = {late.Id}; UPDATE dbo.Payments SET IDPaymentStatus = 8 WHERE IDPayment = {late.Payment};");
        var provider = new Checkouts { [$"ch_{paid.Payment}"] = ("paid", 17000), [$"ch_{late.Payment}"] = ("paid", 17000) };
        using var host = CheckingHost(provider);
        var job = host.Services.GetRequiredService<CardReconciliation>();

        await job.RunAsync(TestContext.Current.CancellationToken);
        await database.ExecuteAsync($"UPDATE dbo.Refunds SET Status = N'Processed' WHERE IDPayment = {late.Payment}");
        await job.RunAsync(TestContext.Current.CancellationToken);
        var again = await DeliverAsync(host, Event("intent.succeeded", late.Payment, 17000, null));

        again.ShouldBe((HttpStatusCode.OK, "Orphan"));
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {paid.Payment}")).ShouldBe(3);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.PaymentStatusHistory WHERE IDPayment = {paid.Payment} AND Source = 'Reconciliation' AND IDUser IS NULL")).ShouldBe(1);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {unpaid.Payment}")).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Refunds WHERE IDPayment = {late.Payment}")).ShouldBe(1);
    }

    // Lo que leen la verificación y la conciliación, y lo que completa la comisión, con la cuenta de la aplicación
    [Theory]
    [InlineData("SELECT 1 FROM dbo.Payments WHERE IDPayment = 0 AND ProviderFee IS NULL")]
    [InlineData("SELECT IDPayment, IDPaymentStatus, Provider, ExternalReference FROM dbo.Payments WHERE CreatedAt >= SYSUTCDATETIME()")]
    [InlineData("SELECT 1 FROM dbo.Orders WHERE IDOrder = 0 AND IDUser = 0")]
    public async Task The_application_account_can_check_a_charge(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private WebApplicationFactory<Program> CheckingHost(Checkouts provider) =>
        new DatabaseApiFactory(database.ConnectionString).WithWebHostBuilder(host => host
            .UseSetting("Payments:Card:Recurrente:SecretKey", string.Concat("sk_", "test_", "prueba"))
            .UseSetting("Payments:Card:Recurrente:WebhookSecret", string.Concat("whsec_", Convert.ToBase64String(WebhookKey)))
            .ConfigureTestServices(services =>
                services.AddHttpClient(CardSettings.Recurrente).ConfigurePrimaryHttpMessageHandler(() => provider)));

    private async Task<(HttpStatusCode Status, string? Outcome)> VerifyAsync(WebApplicationFactory<Program> host, int order, int? actor = null)
    {
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orders/{order}/payment/verify");
        request.Headers.Authorization = new("Bearer", TestTokens.Sign("Customer", (actor ?? _customer).ToString(CultureInfo.InvariantCulture)));
        request.Headers.Add("Idempotency-Key", $"prueba-ver-{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        if (response.IsSuccessStatusCode)
        {
            OpenApiContract.Load().Check("POST", "/api/v1/orders/{id}/payment/verify", 200, body!).ShouldBeEmpty();
        }

        return (response.StatusCode, response.IsSuccessStatusCode ? body!["outcome"]!.GetValue<string>() : null);
    }

    // Responde como la consulta de un cobro de Recurrente; de los que no conoce, 404
    private sealed class Checkouts : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Status, long Amount)> _states = [];

        public int Asked { get; private set; }

        public (string Status, long Amount) this[string reference]
        {
            set => _states[reference] = value;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            var found = _states.TryGetValue(request.RequestUri!.Segments[^1], out var state);
            return Task.FromResult(new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                Content = JsonContent.Create(new { status = state.Status, total_in_cents = state.Amount, currency = "GTQ" }),
            });
        }
    }
}
