using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

// cspell:ignore Caja rota

namespace ShopCart.Host.Tests;

public sealed partial class OrderWritesTests
{
    [Fact]
    public async Task Returns_an_order_in_parts_like_the_procedure()
    {
        // 19.99 entre dos unidades cae en el empate exacto y 100.01 entre tres paquetes no es exacto
        var reference = await OrderAsync(5, "Delivery", 0.01m, 49.99m);
        var order = await OrderAsync(5, "Delivery", 0.01m, 49.99m);
        (int Units, int Packs)[] steps = [(0, 1), (1, 1), (1, 1)];

        foreach (var (units, packs) in steps)
        {
            var expected = (await database.QueryAsync($"""
                DECLARE @text VARCHAR(25);
                EXEC dbo.SP_Returns_Register @IDActor = {_operator}, @IDOrder = {reference}, @Reason = N'  Caja rota  ',
                     @Lines = N'{await LinesAsync(reference, units, packs)}', @RefundAmountText = @text OUTPUT;
                SELECT Amount = @text;
                """))[0]["Amount"];

            var reply = await ReturnAsync(order, _operator, "Operator", await LinesAsync(order, units, packs), "  Caja rota  ");

            reply.Status.ShouldBe(HttpStatusCode.Created);
            reply.Body!["refundAmount"]!.GetValue<string>().ShouldBe((string)expected!);
            (await ReturnSnapshotAsync(order)).ShouldBe(await ReturnSnapshotAsync(reference));
        }

        (await IdAsync($"SELECT CAST(IDOrderStatus AS INT) AS Id FROM dbo.Orders WHERE IDOrder = {order}")).ShouldBe(8);
        (await IdAsync($"SELECT CAST(SUM(RefundAmount) * 100 AS INT) AS Id FROM dbo.Returns WHERE IDOrder = {order}")).ShouldBe(12000);
    }

    [Theory]
    [InlineData(3, 1, "Operator", "INVALID_STATE_TRANSITION", "Only a delivered order can be returned.")]
    [InlineData(5, 4, "Operator", "RETURN_QUANTITY_EXCEEDED", "A line has fewer units pending return than requested.")]
    public async Task Refuses_a_return_that_does_not_fit_the_order(int status, int packs, string role, string code, string message)
    {
        var order = await OrderAsync(status, "Delivery");
        var before = await ReturnSnapshotAsync(order);

        var reply = await ReturnAsync(order, _operator, role, await LinesAsync(order, 0, packs));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
        reply.Body["error"]!["message"]!.GetValue<string>().ShouldBe(message);
        (await ReturnSnapshotAsync(order)).ShouldBe(before);
    }

    [Fact]
    public async Task Refuses_the_line_of_another_order_and_an_unknown_order()
    {
        var order = await OrderAsync(5, "Delivery");
        var other = await OrderAsync(5, "Delivery");
        var lines = await LinesAsync(other, 1, 0);

        var foreign = await ReturnAsync(order, _operator, "Operator", lines);
        var unknown = await ReturnAsync(int.MaxValue, _operator, "Operator", lines);

        foreign.Status.ShouldBe(HttpStatusCode.NotFound);
        foreign.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Order line not found.");
        unknown.Status.ShouldBe(HttpStatusCode.NotFound);
        unknown.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Order not found.");
    }

    [Theory]
    [InlineData("""{"reason":"x","lines":[]}""", "VALIDATION_ERROR")]
    [InlineData("""{"reason":"x"}""", "VALIDATION_ERROR")]
    [InlineData("""{"reason":"  ","lines":[{"idOrderLine":1,"quantity":1}]}""", "VALIDATION_ERROR")]
    [InlineData("""{"reason":"x","lines":[{"idOrderLine":1,"quantity":0}]}""", "VALIDATION_ERROR")]
    [InlineData("""{"reason":"x","lines":[{"idOrderLine":1,"quantity":1},{"idOrderLine":1,"quantity":2}]}""", "INVALID_PARAMETER")]
    public async Task Refuses_a_badly_written_return(string json, string code)
    {
        var order = await OrderAsync(5, "Delivery");

        var reply = await SendAsync(HttpMethod.Post, $"/api/v1/admin/orders/{order}/returns", _operator, "Operator", json);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
    }

    [Fact]
    public async Task A_customer_cannot_register_a_return()
    {
        var order = await OrderAsync(5, "Delivery");

        var reply = await ReturnAsync(order, _customer, "Customer", await LinesAsync(order, 1, 0));

        reply.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Ten_simultaneous_returns_give_back_only_what_was_sold()
    {
        var order = await OrderAsync(5, "Delivery", 0m, 49.99m);
        var lines = await LinesAsync(order, 0, 1);
        var before = await OnHandAsync();

        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ReturnAsync(order, _operator, "Operator", lines)));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(3);
        replies.Count(reply => reply.Status == HttpStatusCode.UnprocessableEntity).ShouldBe(7);
        (await OnHandAsync() - before).ShouldBe(18);
        (await IdAsync($"SELECT CAST(SUM(RefundAmount) * 100 AS INT) AS Id FROM dbo.Returns WHERE IDOrder = {order}")).ShouldBe(10001);
        (await RefundsAsync(order)).ShouldBe(3);
    }

    [Fact]
    public async Task Offers_the_actions_that_the_function_offered_and_only_edges_of_the_graph()
    {
        (int Actor, string Role, int RoleId)[] viewers = [(_customer, "Customer", 1), (_operator, "Operator", 2), (_administrator, "Administrator", 3)];
        foreach (var fulfilment in new[] { "Delivery", "Pickup" })
        {
            for (var status = 1; status <= 8; status++)
            {
                var order = await OrderAsync(status, fulfilment);
                foreach (var (actor, role, roleId) in viewers)
                {
                    var rows = await database.QueryAsync(
                        $"SELECT Action, Allowed, OperatorOnly FROM dbo.FU_Orders_AllowedActions({status}, N'{fulfilment}', {roleId})");
                    var path = roleId == 1 ? $"/api/v1/orders/{order}" : $"/api/v1/admin/orders/{order}";
                    var reply = await SendAsync(HttpMethod.Get, path, actor, role, null);

                    reply.Status.ShouldBe(HttpStatusCode.OK);
                    var allowed = Names(reply.Body!["allowedActions"]!);
                    allowed.ShouldBe(rows.Where(row => (bool)row["Allowed"]!).Select(row => (string)row["Action"]!).Order(StringComparer.Ordinal));
                    Names(reply.Body["operatorOnlyActions"]!).ShouldBe(roleId == 1
                        ? []
                        : rows.Where(row => !(bool)row["Allowed"]! && (bool)row["OperatorOnly"]!).Select(row => (string)row["Action"]!));

                    foreach (var action in allowed)
                    {
                        var targets = action switch
                        {
                            "Prepare" => "3",
                            "Dispatch" => "4",
                            "Deliver" => "5",
                            "Cancel" => "6",
                            _ => "7, 8",
                        };
                        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.OrderStatusTransitions WHERE IDFromStatus = {status} AND IDToStatus IN ({targets})"))
                            .ShouldBeGreaterThan(0, $"{action} from {status}");
                    }
                }
            }
        }
    }

    private static List<string> Names(JsonNode array) => [.. array.AsArray().Select(item => item!.GetValue<string>())];

    private Task<ApiWriteResponse> ReturnAsync(int order, int actor, string role, string lines, string reason = "Caja rota") =>
        SendAsync(HttpMethod.Post, $"/api/v1/admin/orders/{order}/returns", actor, role,
            new JsonObject { ["reason"] = reason, ["lines"] = JsonNode.Parse(lines) }.ToJsonString());

    // Las líneas a devolver: tantas unidades sueltas y tantos paquetes, omitiendo lo que vaya a cero
    private async Task<string> LinesAsync(int order, int units, int packs)
    {
        var lines = new JsonArray();
        foreach (var (variant, quantity) in new[] { (_unit, units), (_pack, packs) })
        {
            if (quantity > 0)
            {
                var line = await IdAsync($"SELECT IDOrderLine AS Id FROM dbo.OrderLines WHERE IDOrder = {order} AND IDVariant = {variant}");
                lines.Add(new JsonObject { ["idOrderLine"] = line, ["quantity"] = quantity });
            }
        }

        return lines.ToJsonString();
    }

    private async Task<string> ReturnSnapshotAsync(int order)
    {
        var rows = await database.QueryAsync($"""
            SELECT Line = CONCAT(N'return ', Type, N' ', RefundAmount, N' ', IDUser, N' [', Reason, N']') FROM dbo.Returns WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'returned ', l.SKU, N' ', r.Quantity, N' ', r.RefundAmount)
                      FROM dbo.ReturnLines AS r JOIN dbo.OrderLines AS l ON l.IDOrderLine = r.IDOrderLine WHERE l.IDOrder = {order}
            UNION ALL SELECT CONCAT(N'line ', SKU, N' ', ReturnedQuantity) FROM dbo.OrderLines WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'return audit ', a.Action, N' ', a.IDUser) FROM dbo.AuditLog AS a
                      JOIN dbo.Returns AS t ON a.EntityKey = CAST(t.IDReturn AS NVARCHAR(40))
                      WHERE a.Module = N'Orders' AND a.EntityName = N'Return' AND t.IDOrder = {order}
            """);
        var returns = string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));

        // El reembolso de una devolución apunta a ella y el del gemelo a la suya: se compara aparte, sin el identificador
        var refunds = await database.QueryAsync($"""
            SELECT Line = CONCAT(N'refund ', r.Amount, N' ', r.Status, N' [', r.Reason, N']')
            FROM dbo.Refunds AS r JOIN dbo.Payments AS p ON p.IDPayment = r.IDPayment WHERE p.IDOrder = {order}
            """);
        var state = (await SnapshotAsync(order)).Split('\n').Where(line => !line.StartsWith("refund ", StringComparison.Ordinal));
        return string.Join('\n', [returns, .. state, .. refunds.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal)]);
    }
}
