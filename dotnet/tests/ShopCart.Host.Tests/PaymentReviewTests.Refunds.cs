// cspell:ignore prueba
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El cierre de los reembolsos (antes <c>SP_Refunds_Mark</c>), sobre los mismos pedidos gemelos.</summary>
public sealed partial class PaymentReviewTests
{
    [Theory]
    [InlineData("170.00", "Processed", 7)]
    [InlineData("100.00", "Processed", 3)]
    [InlineData("170.00", "Failed", 3)]
    public async Task Closing_a_refund_leaves_what_the_procedure_leaves(string amount, string status, int paymentStatus)
    {
        var subject = await RefundedOrderAsync(amount);
        var twin = await RefundedOrderAsync(amount);
        var reference = status == "Processed" ? "TRF-1" : null;

        var reply = await MarkAsync(subject.Refund, status, reference);
        await database.ExecuteAsync($"""
            EXEC dbo.SP_Refunds_Mark @IDActor = {_administrator}, @IDRefund = {twin.Refund}, @Status = N'{status}',
                 @ExternalReference = {(reference is null ? "NULL" : $"N'{reference}'")};
            """);

        reply.ShouldBe((HttpStatusCode.OK, status));
        (await RefundSnapshotAsync(subject)).ShouldBe(await RefundSnapshotAsync(twin));
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.VW_Reconciliation_Amounts WHERE EntityKey = N'{subject.Payment}'")).ShouldBe(0);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {subject.Payment}")).ShouldBe(paymentStatus);
    }

    // Un cobro que llegó tarde nunca estuvo en el libro: se anota al devolverlo
    [Fact]
    public async Task A_late_charge_enters_the_ledger_when_it_is_returned()
    {
        var order = await RefundedOrderAsync("170.00", approved: false);

        var reply = await MarkAsync(order.Refund, "Processed", "TRF-2");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment}")).ShouldBe(2);
        (await NumberAsync($"SELECT SUM(Amount) FROM dbo.FinancialMovements WHERE IDPayment = {order.Payment}")).ShouldBe(0);
    }

    [Fact]
    public async Task A_refund_is_processed_once_and_a_failed_one_can_be_retried()
    {
        var order = await RefundedOrderAsync("170.00");

        var failed = await MarkAsync(order.Refund, "Failed", null);
        var processed = await MarkAsync(order.Refund, "Processed", "TRF-3");
        var repeated = await MarkAsync(order.Refund, "Processed", "TRF-4");
        var undone = await MarkAsync(order.Refund, "Failed", null);

        new[] { failed.Status, processed.Status, repeated.Status }.ShouldAllBe(status => status == HttpStatusCode.OK);
        undone.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDRefund = {order.Refund}")).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Refunds WHERE IDRefund = {order.Refund} AND ExternalReference = N'TRF-3'")).ShouldBe(1);
    }

    [Theory]
    [InlineData("Processed", null, null, HttpStatusCode.BadRequest)]
    [InlineData("Processed", "   ", null, HttpStatusCode.BadRequest)]
    [InlineData("Pending", "TRF", null, HttpStatusCode.BadRequest)]
    [InlineData("Failed", null, 999999, HttpStatusCode.NotFound)]
    public async Task Refuses_what_cannot_be_closed(string status, string? reference, int? refund, HttpStatusCode expected)
    {
        var order = await RefundedOrderAsync("170.00");

        var reply = await MarkAsync(refund ?? order.Refund, status, reference);

        reply.Status.ShouldBe(expected);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Refunds WHERE IDRefund = {order.Refund} AND Status = N'Pending'")).ShouldBe(1);
    }

    [Fact]
    public async Task Only_an_administrator_that_still_is_one_closes_a_refund()
    {
        var order = await RefundedOrderAsync("170.00");

        (await MarkAsync(order.Refund, "Failed", null, _operator, "Operator")).Status.ShouldBe(HttpStatusCode.Forbidden);
        // El testigo dice administrador, pero la cuenta ya no lo es
        (await MarkAsync(order.Refund, "Failed", null, _operator)).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    // Las pruebas entran como sa: cada sentencia propia de este cierre se comprueba con la cuenta de la aplicación
    [Theory]
    [InlineData("UPDATE dbo.Refunds SET Status = Status, ExternalReference = N'a', ProcessedAt = NULL WHERE IDRefund = 0")]
    [InlineData("SELECT SUM(Amount) FROM dbo.Refunds WHERE IDPayment = 0 AND Status = N'Processed'")]
    [InlineData("INSERT dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount) SELECT 0, 0, N'Charge', 1 WHERE 1 = 0 AND NOT EXISTS (SELECT 1 FROM dbo.FinancialMovements WHERE IDPayment = 0 AND Type = N'Charge')")]
    public async Task The_application_account_can_close_a_refund(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private async Task<(int Id, int Payment, int Refund)> RefundedOrderAsync(string amount, bool approved = true)
    {
        var order = await OrderAsync(Card, null);
        if (approved)
        {
            await database.ExecuteAsync($"""
                UPDATE dbo.Payments SET IDPaymentStatus = 3 WHERE IDPayment = {order.Payment};
                INSERT dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount) VALUES ({order.Id}, {order.Payment}, N'Charge', 170.00);
                """);
        }

        await database.ExecuteAsync(
            $"INSERT dbo.Refunds (IDPayment, Amount, Reason, Status) VALUES ({order.Payment}, {amount}, N'Prueba', N'Pending')");
        return (order.Id, order.Payment, await NumberAsync($"SELECT IDRefund FROM dbo.Refunds WHERE IDPayment = {order.Payment}"));
    }

    private async Task<string> RefundSnapshotAsync((int Id, int Payment, int Refund) order)
    {
        var rows = await database.QueryAsync($"""
            SELECT Line = CONCAT(N'refund ', Status, N' [', ExternalReference, N'] ', IIF(ProcessedAt IS NULL, 0, 1)) FROM dbo.Refunds WHERE IDRefund = {order.Refund}
            UNION ALL SELECT CONCAT(N'audit ', Action, N' ', PreviousValue, N' ', NewValue, N' ', IDUser) FROM dbo.AuditLog
                      WHERE Module = N'Payments' AND EntityName = N'Refund' AND EntityKey = N'{order.Refund}'
            """);
        return await SnapshotAsync((order.Id, order.Payment)) + "\n" + string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));
    }

    private async Task<(HttpStatusCode Status, string? Result)> MarkAsync(
        int refund, string status, string? reference, int? actor = null, string role = "Administrator")
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/v1/admin/refunds/{refund}")
        {
            Content = new StringContent(
                new JsonObject { ["status"] = status, ["externalReference"] = reference }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", TestTokens.Sign(role, (actor ?? _administrator).ToString(CultureInfo.InvariantCulture)));
        request.Headers.Add("Idempotency-Key", $"prueba-ree-{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        if (response.IsSuccessStatusCode)
        {
            OpenApiContract.Load().Check("PATCH", "/api/v1/admin/refunds/{id}", 200, body!).ShouldBeEmpty();
        }

        return (response.StatusCode, response.IsSuccessStatusCode ? body!["status"]!.GetValue<string>() : null);
    }
}
