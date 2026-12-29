using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Cambiar el estado, cancelar y devolver pedidos. Lo que escribe .NET se compara con lo que escribían los procedimientos, que
/// la base de pruebas conserva como referencia, sobre dos pedidos iguales.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class OrderWritesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    // cspell:disable
    private const string Cleanup = """
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'ESC-%';
        DELETE FROM dbo.Refunds WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DISABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DISABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.PaymentStatusHistory WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DELETE FROM dbo.OrderStatusHistory WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.InventoryMovements WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.ReturnLines WHERE IDReturn IN (SELECT IDReturn FROM dbo.Returns WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DELETE FROM dbo.Returns WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.ReservationLines WHERE IDReservation IN (SELECT IDReservation FROM dbo.Reservations WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DELETE FROM dbo.Reservations WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@escrituras.test');
        DELETE FROM dbo.OrderLines WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-esc-%';
        """;

    private int _customer;
    private int _other;
    private int _operator;
    private int _administrator;
    private int _unit;
    private int _pack;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        foreach (var (role, name) in new[] { (1, "cliente"), (1, "otro"), (2, "operador"), (3, "admin") })
        {
            await database.ExecuteAsync($"""
                IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'{name}@escrituras.test')
                  INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES ({role}, N'{name}@escrituras.test', N'x', N'Escrituras {name}');
                """);
        }

        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Branches WHERE Name = N'Prueba escrituras sucursal')
              INSERT dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Prueba escrituras sucursal', N'1a calle', N'Guatemala', N'Guatemala');
            """);
        var suffix = Guid.NewGuid().ToString("N")[..12];
        await database.ExecuteAsync($"""
            INSERT dbo.Categories (Name) VALUES (N'Prueba esc {suffix}');
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (SCOPE_IDENTITY(), N'Prueba esc {suffix}', 0);
            DECLARE @product INT = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (@product, N'ESC-{suffix}', 10.00, 100);
            INSERT dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant) VALUES (@product, N'ESC-{suffix}-6', 50.00, 6, SCOPE_IDENTITY());
            """);
        _customer = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@escrituras.test'");
        _other = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'otro@escrituras.test'");
        _operator = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'operador@escrituras.test'");
        _administrator = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'admin@escrituras.test'");
        _unit = await IdAsync($"SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'ESC-{suffix}'");
        _pack = await IdAsync($"SELECT IDVariant AS Id FROM dbo.Variants WHERE SKU = N'ESC-{suffix}-6'");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Theory]
    [InlineData(2, "Delivery", 3, "InPreparation")]
    [InlineData(3, "Delivery", 4, "Dispatched")]
    [InlineData(4, "Delivery", 5, "Delivered")]
    [InlineData(3, "Pickup", 5, "Delivered")]
    public async Task Moves_an_order_like_the_procedure(int from, string fulfilment, int to, string name)
    {
        var reference = await OrderAsync(from, fulfilment);
        var order = await OrderAsync(from, fulfilment);
        await database.ExecuteAsync($"EXEC dbo.SP_Orders_ChangeStatus @IDActor = {_operator}, @IDOrder = {reference}, @NewStatus = {to}, @Comment = N'  Lista  '");

        var reply = await StatusAsync(order, name, _operator, "Operator", "  Lista  ");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["idOrderStatus"]!.GetValue<int>().ShouldBe(to);
        (await SnapshotAsync(order)).ShouldBe(await SnapshotAsync(reference));
    }

    [Theory]
    [InlineData(2, "Delivery", "Dispatched", "Operator", "INVALID_STATE_TRANSITION", "The order cannot move from its current status to the requested one.")]
    [InlineData(3, "Delivery", "InPreparation", "Operator", "INVALID_STATE_TRANSITION", "The order cannot move from its current status to the requested one.")]
    [InlineData(3, "Delivery", "Delivered", "Operator", "INVALID_STATE_TRANSITION", "A delivery order must be dispatched before it is delivered.")]
    [InlineData(3, "Pickup", "Dispatched", "Operator", "INVALID_STATE_TRANSITION", "A pickup order is handed over at the branch and is never dispatched.")]
    [InlineData(4, "Delivery", "Delivered", "Administrator", "BUSINESS_RULE_VIOLATION", "Only an operator can mark a home delivery order as delivered.")]
    public async Task Refuses_a_step_that_does_not_belong_to_the_order(int from, string fulfilment, string name, string role, string code, string message)
    {
        var order = await OrderAsync(from, fulfilment);
        var before = await SnapshotAsync(order);

        var reply = await StatusAsync(order, name, role == "Operator" ? _operator : _administrator, role);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
        reply.Body["error"]!["message"]!.GetValue<string>().ShouldBe(message);
        (await SnapshotAsync(order)).ShouldBe(before);
    }

    [Theory]
    [InlineData(2, "Customer")]
    [InlineData(2, "Operator")]
    [InlineData(3, "Customer")]
    public async Task Cancels_a_paid_order_like_the_procedure(int status, string role)
    {
        var reference = await OrderAsync(status, "Delivery");
        var order = await OrderAsync(status, "Delivery");
        var actor = role == "Customer" ? _customer : _operator;
        var before = await OnHandAsync();
        await database.ExecuteAsync($"EXEC dbo.SP_Orders_Cancel @IDActor = {actor}, @IDOrder = {reference}, @Reason = N'Ya no lo quiero'");
        var restocked = await OnHandAsync() - before;

        var reply = await CancelAsync(order, actor, role, "Ya no lo quiero");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["statusName"]!.GetValue<string>().ShouldBe("Cancelled");
        // Dos sueltas y tres paquetes de seis
        restocked.ShouldBe(20);
        (await OnHandAsync() - before).ShouldBe(40);
        (await SnapshotAsync(order)).ShouldBe(await SnapshotAsync(reference));
    }

    [Theory]
    [InlineData("Customer", "Cancelled by the customer")]
    [InlineData("Operator", "Cancelled by staff")]
    public async Task Cancels_an_unpaid_order_releasing_what_it_held(string role, string reason)
    {
        var order = await OrderAsync(1, "Delivery");
        var actor = role == "Customer" ? _customer : _operator;
        var reserved = await ReservedAsync();

        var reply = await CancelAsync(order, actor, role, null);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["statusName"]!.GetValue<string>().ShouldBe("Cancelled");
        (await ReservedAsync()).ShouldBe(reserved - 20);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Payments WHERE IDOrder = {order} AND IDPaymentStatus = 8")).ShouldBe(1);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.OrderStatusHistory WHERE IDOrder = {order} AND Comment = N'{reason}'")).ShouldBe(1);
        (await RefundsAsync(order)).ShouldBe(0);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Refuses_to_cancel_what_already_left_the_bakery(int status)
    {
        var order = await OrderAsync(status, "Delivery");

        var reply = await CancelAsync(order, _customer, "Customer", null);

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("INVALID_STATE_TRANSITION");
    }

    [Fact]
    public async Task Cancelling_twice_changes_nothing_the_second_time()
    {
        var order = await OrderAsync(2, "Delivery");
        (await CancelAsync(order, _customer, "Customer", "Primera")).Status.ShouldBe(HttpStatusCode.OK);
        var once = await SnapshotAsync(order);

        var again = await CancelAsync(order, _customer, "Customer", "Segunda");

        again.Status.ShouldBe(HttpStatusCode.OK);
        (await SnapshotAsync(order)).ShouldBe(once);
    }

    [Fact]
    public async Task Hides_the_order_of_another_customer()
    {
        var order = await OrderAsync(2, "Delivery");

        var reply = await CancelAsync(order, _other, "Customer", null);

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
        (await RefundsAsync(order)).ShouldBe(0);
    }

    [Theory]
    [InlineData("POST", "/cancel", """{"reason":"   "}""", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("PATCH", "/status", """{"status":"Paid"}""", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("PATCH", "/status", "{}", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("PATCH", "/status", """{"status":"Dispatched"}""", "Customer", HttpStatusCode.Forbidden)]
    public async Task Refuses_bad_input_and_the_wrong_caller(string method, string action, string body, string role, HttpStatusCode expected)
    {
        var order = await OrderAsync(3, "Delivery");
        var path = action == "/cancel" ? $"/api/v1/orders/{order}/cancel" : $"/api/v1/admin/orders/{order}/status";

        var reply = await SendAsync(new HttpMethod(method), path, role == "Customer" ? _customer : _operator, role, body);

        reply.Status.ShouldBe(expected);
    }

    [Fact]
    public async Task Ten_simultaneous_cancellations_refund_and_restock_once()
    {
        var order = await OrderAsync(2, "Delivery");
        var before = await OnHandAsync();

        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => CancelAsync(order, _customer, "Customer", null)));

        replies.Select(reply => reply.Status).ShouldAllBe(status => status == HttpStatusCode.OK);
        (await RefundsAsync(order)).ShouldBe(1);
        (await OnHandAsync() - before).ShouldBe(20);
    }

    [Fact]
    public async Task A_cancellation_racing_a_dispatch_leaves_one_winner()
    {
        var order = await OrderAsync(3, "Delivery");

        var replies = await Task.WhenAll(CancelAsync(order, _customer, "Customer", null), StatusAsync(order, "Dispatched", _operator, "Operator"));

        replies.Count(reply => reply.Status == HttpStatusCode.OK).ShouldBe(1);
        var status = await IdAsync($"SELECT CAST(IDOrderStatus AS INT) AS Id FROM dbo.Orders WHERE IDOrder = {order}");
        (await RefundsAsync(order)).ShouldBe(status == 6 ? 1 : 0);
    }

    private Task<ApiWriteResponse> CancelAsync(int order, int actor, string role, string? reason) =>
        SendAsync(HttpMethod.Post, $"/api/v1/orders/{order}/cancel", actor, role, reason is null ? null : new JsonObject { ["reason"] = reason }.ToJsonString());

    private Task<ApiWriteResponse> StatusAsync(int order, string status, int actor, string role, string? comment = null) =>
        SendAsync(HttpMethod.Patch, $"/api/v1/admin/orders/{order}/status", actor, role, new JsonObject { ["status"] = status, ["comment"] = comment }.ToJsonString());

    private Task<ApiWriteResponse> SendAsync(HttpMethod method, string path, int actor, string role, string? json) =>
        ApiClient.SendAsync(database, method, path, TestTokens.Sign(role, actor.ToString(CultureInfo.InvariantCulture)), json, $"prueba-esc-{Guid.NewGuid():N}");

    // Un pedido con dos unidades sueltas y tres paquetes de seis, con lo que tendría en ese estado: reserva si no se ha pagado y pago aprobado si ya
    private async Task<int> OrderAsync(int status, string fulfilment, decimal unitDiscount = 0m, decimal packDiscount = 0m)
    {
        var number = $"ESC-{Guid.NewGuid():N}"[..20];
        var delivery = fulfilment == "Delivery";
        await database.ExecuteAsync($"""
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, FulfilmentType, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality,
                               DeliveryDepartment, IDBranch, PickupBranchName, PickupBranchAddress, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, PaidAt)
            VALUES (N'{number}', {_customer}, {status}, N'{fulfilment}',
                    {(delivery ? "N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', NULL, NULL, NULL" : "NULL, NULL, NULL, NULL, NULL, (SELECT IDBranch FROM dbo.Branches WHERE Name = N'Prueba escrituras sucursal'), N'Centro', N'1a calle'")},
                    '2030-05-01', 170.00, 0, 0, 170.00, 151.79, 18.21, {(status == 1 ? "NULL" : "'2030-04-01'")});
            DECLARE @order INT = SCOPE_IDENTITY();
            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity)
            SELECT @order, v.IDVariant, p.IDCategory, v.SKU, N'Pan', N'', IIF(v.IDVariant = {_unit}, 2, 3), v.Price,
                   d.LineDiscount, v.Price * IIF(v.IDVariant = {_unit}, 2, 3) - d.LineDiscount, 0
            FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            CROSS APPLY (SELECT LineDiscount = CAST(IIF(v.IDVariant = {_unit}, {Amount(unitDiscount)}, {Amount(packDiscount)}) AS DECIMAL(18,2))) AS d
            WHERE v.IDVariant IN ({_unit}, {_pack});
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
            VALUES (@order, 2, {(status == 1 ? 1 : 3)}, 170.00, N'{number}', '2030-01-01');
            IF {status} = 1
            BEGIN
              DECLARE @cart INT = (SELECT IDCart FROM dbo.Carts WHERE IDUser = {_customer} AND Status = N'Active');
              IF @cart IS NULL BEGIN INSERT dbo.Carts (IDUser, Status) VALUES ({_customer}, N'Active'); SET @cart = SCOPE_IDENTITY(); END;
              INSERT dbo.Reservations (IDCart, IDUser, IDOrder, Status, ExpiresAt) VALUES (@cart, {_customer}, @order, N'Active', '2030-01-01');
              INSERT dbo.ReservationLines (IDReservation, IDVariant, Quantity)
              SELECT SCOPE_IDENTITY(), IDVariant, Quantity FROM dbo.OrderLines WHERE IDOrder = @order;
              UPDATE dbo.Variants SET ReservedStock = ReservedStock + 20 WHERE IDVariant = {_unit};
            END;
            """);
        return await IdAsync($"SELECT IDOrder AS Id FROM dbo.Orders WHERE OrderNumber = N'{number}'");
    }

    private static string Amount(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    // Lo que deja un cambio, sin lo que distingue a un pedido de su gemelo (identificadores, número y hora)
    private async Task<string> SnapshotAsync(int order)
    {
        var rows = await database.QueryAsync($"""
            SELECT Line = CONCAT(N'order ', IDOrderStatus) FROM dbo.Orders WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'history ', IDPreviousStatus, N' ', IDNewStatus, N' ', IDUser, N' [', Comment, N']') FROM dbo.OrderStatusHistory WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'payment ', IDPaymentStatus) FROM dbo.Payments WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'refund ', r.Amount, N' ', r.Status, N' ', r.IDReturn, N' [', r.Reason, N']')
                      FROM dbo.Refunds AS r JOIN dbo.Payments AS p ON p.IDPayment = r.IDPayment WHERE p.IDOrder = {order}
            UNION ALL SELECT CONCAT(N'movement ', IDVariant, N' ', IDInventoryMovementType, N' ', Quantity, N' ', IDUser, N' ', LEFT(Reason, CHARINDEX(N' order ', Reason) + 6))
                      FROM dbo.InventoryMovements WHERE IDOrder = {order}
            UNION ALL SELECT CONCAT(N'audit ', Action, N' ', PreviousValue, N' ', NewValue, N' ', IDUser)
                      FROM dbo.AuditLog WHERE Module = N'Orders' AND EntityName = N'Order' AND EntityKey = N'{order}'
            """);
        return string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));
    }

    private Task<int> OnHandAsync() => IdAsync($"SELECT OnHandStock AS Id FROM dbo.Variants WHERE IDVariant = {_unit}");

    private Task<int> ReservedAsync() => IdAsync($"SELECT ReservedStock AS Id FROM dbo.Variants WHERE IDVariant = {_unit}");

    private Task<int> RefundsAsync(int order) =>
        IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Refunds AS r JOIN dbo.Payments AS p ON p.IDPayment = r.IDPayment WHERE p.IDOrder = {order}");

    private async Task<int> IdAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;
}
