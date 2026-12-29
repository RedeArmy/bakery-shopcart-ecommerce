using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las lecturas de pedidos comparadas con los procedimientos que reemplazan (SP_Orders_List, SP_Orders_Track, que la base de
/// pruebas conserva como referencia) y SP_Orders_GetDetail).
/// </summary>
[Trait("Category", "Database")]
public sealed class OrderReadsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    // cspell:disable
    private const string Cleanup = """
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'LEC-%';
        -- Los historiales son inmutables: solo la limpieza de la prueba los borra
        DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DISABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DELETE FROM dbo.PaymentStatusHistory WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DELETE FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.OrderStatusHistory WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.OrderLines WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Variants WHERE SKU LIKE N'LEC-%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba lecturas%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba lecturas%';
        DELETE FROM dbo.Branches WHERE Name LIKE N'Prueba lecturas%';
        DELETE FROM dbo.Users WHERE Email LIKE N'%@lecturas.test';
        """;

    private int _customer;
    private int _other;
    private int _operator;
    private int _administrator;
    private int _delivery;
    private int _pickup;
    private int _foreign;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES
              (1, N'cliente@lecturas.test', N'x', N'Cliente lecturas'), (1, N'otro@lecturas.test', N'x', N'Otro lecturas'),
              (2, N'operador@lecturas.test', N'x', N'Operador lecturas'), (3, N'admin@lecturas.test', N'x', N'Admin lecturas');
            INSERT dbo.Categories (Name) VALUES (N'Prueba lecturas');
            INSERT dbo.Products (IDCategory, Name) SELECT IDCategory, N'Prueba lecturas pastel' FROM dbo.Categories WHERE Name = N'Prueba lecturas';
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) SELECT IDProduct, N'LEC-1', 100.00, 10 FROM dbo.Products WHERE Name = N'Prueba lecturas pastel';
            INSERT dbo.Branches (Name, Line1, Municipality, Department) VALUES (N'Prueba lecturas sucursal', N'1a calle', N'Guatemala', N'Guatemala');

            DECLARE @customer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@lecturas.test');
            DECLARE @other INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'otro@lecturas.test');
            DECLARE @branch INT = (SELECT IDBranch FROM dbo.Branches WHERE Name = N'Prueba lecturas sucursal');

            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               DeliveryNotes, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CouponCode, CreatedAt, PaidAt)
            VALUES (N'LEC-0001', @customer, 4, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala',
                    N'Portón negro', '2026-05-01', 250.50, 0.50, 0, 250.00, 223.21, 26.79, N'BIENVENIDA', '2026-02-01T10:00:00', '2026-02-01T11:00:00.250');
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat,
                               CreatedAt, PaidAt, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress)
            VALUES (N'LEC-0002', @customer, 1, '2026-05-02', 100.00, 0, 0, 100.00, 89.29, 10.71, '2026-02-02T10:00:00', NULL,
                    N'Pickup', @branch, N'Prueba lecturas sucursal', N'1a calle');
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt, PaidAt)
            VALUES (N'LEC-0003', @other, 3, N'Eva', N'44444444', N'7a avenida', N'Mixco', N'Guatemala',
                    '2026-05-03', 100.00, 0, 0, 100.00, 89.29, 10.71, '2026-02-03T10:00:00', '2026-02-03T10:30:00');

            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity, Inscription)
            SELECT o.IDOrder, v.IDVariant, p.IDCategory, v.SKU, N'Pastel', N'Grande', 2, 100.00, 0, 200.00, 0, N'Feliz día'
            FROM dbo.Orders AS o CROSS JOIN dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            WHERE o.OrderNumber = N'LEC-0001' AND v.SKU = N'LEC-1';
            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity)
            SELECT o.IDOrder, v.IDVariant, p.IDCategory, v.SKU, N'Pastel', N'', 1, 50.50, 0.50, 50.00, 0
            FROM dbo.Orders AS o CROSS JOIN dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            WHERE o.OrderNumber IN (N'LEC-0001', N'LEC-0002', N'LEC-0003') AND v.SKU = N'LEC-1';

            INSERT dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, CreatedAt, Comment)
            SELECT IDOrder, NULL, 1, '2026-02-01T10:00:00', NULL FROM dbo.Orders WHERE OrderNumber = N'LEC-0001';
            INSERT dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, CreatedAt, Comment)
            SELECT IDOrder, 1, 2, '2026-02-01T11:00:00.250', N'Depósito aprobado' FROM dbo.Orders WHERE OrderNumber = N'LEC-0001';

            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
            SELECT IDOrder, 2, 3, 250.00, N'LEC-pay-1', '2030-01-01' FROM dbo.Orders WHERE OrderNumber = N'LEC-0001';
            INSERT dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, Source, CreatedAt)
            SELECT IDPayment, NULL, 1, N'Job', '2026-02-01T10:00:00' FROM dbo.Payments WHERE IdempotencyKey = N'LEC-pay-1';
            INSERT dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, Source, CreatedAt)
            SELECT IDPayment, 1, 2, N'Customer', '2026-02-01T10:30:00' FROM dbo.Payments WHERE IdempotencyKey = N'LEC-pay-1';
            INSERT dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, Source, CreatedAt)
            SELECT IDPayment, 2, 4, N'Operator', '2026-02-01T10:45:00' FROM dbo.Payments WHERE IdempotencyKey = N'LEC-pay-1';
            """);

        _customer = await UserAsync("cliente");
        _other = await UserAsync("otro");
        _operator = await UserAsync("operador");
        _administrator = await UserAsync("admin");
        _delivery = await OrderAsync("LEC-0001");
        _pickup = await OrderAsync("LEC-0002");
        _foreign = await OrderAsync("LEC-0003");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Theory]
    [InlineData("", "")]
    [InlineData("?status=1", ", @IDOrderStatus = 1")]
    [InlineData("?size=1&page=2", ", @PageNumber = 2, @PageSize = 1")]
    [InlineData("?search=LEC-0003", "")]
    public async Task Lists_own_orders_like_the_procedure_and_ignores_the_staff_filters(string query, string arguments)
    {
        var reply = await GetAsync($"/api/v1/orders{query}", Token(_customer, "Customer"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchListAsync(reply.Body!, $"EXEC dbo.SP_Orders_List @IDActor = {_customer}, @AsStaff = 0{arguments}");
    }

    [Theory]
    [InlineData("?search=LEC-", ", @Search = N'LEC-'")]
    [InlineData("?search=otro@lecturas", ", @Search = N'otro@lecturas'")]
    [InlineData("?search=lec-", ", @Search = N'lec-'")]
    [InlineData("?search=OTRO@Lecturas", ", @Search = N'OTRO@Lecturas'")]
    [InlineData("?search=LEC-&status=3", ", @Search = N'LEC-', @IDOrderStatus = 3")]
    [InlineData("?search=LEC-&size=2&page=2", ", @Search = N'LEC-', @PageNumber = 2, @PageSize = 2")]
    [InlineData("?search=nadie@lecturas", ", @Search = N'nadie@lecturas'")]
    [InlineData("?search=LEC-&from=2026-02-02T00:00:00Z&to=2026-02-03T00:00:00Z", ", @Search = N'LEC-', @From = '2026-02-02', @To = '2026-02-03'")]
    [InlineData("?from=2026-02-01T00:00:00Z&to=2026-02-04T00:00:00Z", ", @From = '2026-02-01', @To = '2026-02-04'")]
    public async Task Lists_every_order_for_the_staff_like_the_procedure(string query, string arguments)
    {
        var reply = await GetAsync($"/api/v1/admin/orders{query}", Token(_operator, "Operator"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchListAsync(reply.Body!, $"EXEC dbo.SP_Orders_List @IDActor = {_operator}, @AsStaff = 1{arguments}");
    }

    // La búsqueda compara en mayúsculas y byte a byte: la «ñ» y las tildes deben comportarse como antes. Sin distinguir mayúsculas,
    // distinguiendo tildes, y una tilde escrita aparte (e + U+0301) cuenta como la letra ya tildada
    [Theory]
    [InlineData("begoña", 1)]
    [InlineData("BEGOÑA", 1)]
    [InlineData("Ñ", 1)]
    [InlineData("begona", 0)]
    [InlineData("núñez", 1)]
    [InlineData("NÚÑEZ", 1)]
    [InlineData("nunez", 0)]
    [InlineData("pérez", 1)]
    [InlineData("PÉREZ", 1)]
    [InlineData("perez", 0)]
    [InlineData("pe\u0301rez", 1)]
    [InlineData("begon\u0303a", 1)]
    public async Task Searches_accents_and_the_enie_like_the_procedure(string search, int found)
    {
        await database.ExecuteAsync("""
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES
              (1, N'begoña.núñez@lecturas.test', N'x', N'Begoña lecturas'), (1, N'josé.pérez@lecturas.test', N'x', N'José lecturas');
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality,
                               DeliveryDepartment, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt)
            SELECT CONCAT(N'LEC-', 1000 + IDUser), IDUser, 1, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala',
                   '2026-05-04', 100.00, 0, 0, 100.00, 89.29, 10.71, '2026-02-04T10:00:00'
            FROM dbo.Users WHERE FullName IN (N'Begoña lecturas', N'José lecturas');
            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity)
            SELECT o.IDOrder, v.IDVariant, p.IDCategory, v.SKU, N'Pastel', N'', 1, 100.00, 0, 100.00, 0
            FROM dbo.Orders AS o JOIN dbo.Users AS u ON u.IDUser = o.IDUser
            CROSS JOIN dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            WHERE u.FullName IN (N'Begoña lecturas', N'José lecturas') AND v.SKU = N'LEC-1';
            """);

        var reply = await GetAsync($"/api/v1/admin/orders?search={Uri.EscapeDataString(search)}", Token(_operator, "Operator"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["total"]!.GetValue<int>().ShouldBe(found);
        await ShouldMatchListAsync(reply.Body, $"EXEC dbo.SP_Orders_List @IDActor = {_operator}, @AsStaff = 1, @Search = N'{search}'");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Shows_an_own_order_like_the_procedure(bool delivery)
    {
        var order = delivery ? _delivery : _pickup;

        var reply = await GetAsync($"/api/v1/orders/{order}", Token(_customer, "Customer"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchDetailAsync(reply.Body!, _customer, asStaff: false, order);
    }

    [Theory]
    [InlineData("Operator")]
    [InlineData("Administrator")]
    public async Task Shows_any_order_to_the_staff_with_the_actions_of_their_role(string role)
    {
        var actor = role == "Operator" ? _operator : _administrator;

        foreach (var order in new[] { _delivery, _pickup, _foreign })
        {
            var reply = await GetAsync($"/api/v1/admin/orders/{order}", Token(actor, role));

            reply.Status.ShouldBe(HttpStatusCode.OK);
            await ShouldMatchDetailAsync(reply.Body!, actor, asStaff: true, order);
        }
    }

    [Fact]
    public async Task Offers_delivery_of_a_dispatched_order_only_to_the_operator()
    {
        var toOperator = await GetAsync($"/api/v1/admin/orders/{_delivery}", Token(_operator, "Operator"));
        var toAdministrator = await GetAsync($"/api/v1/admin/orders/{_delivery}", Token(_administrator, "Administrator"));

        toOperator.Body!["allowedActions"]!.ToJsonString().ShouldBe("""["Deliver"]""");
        toAdministrator.Body!["allowedActions"]!.ToJsonString().ShouldBe("[]");
        toAdministrator.Body["operatorOnlyActions"]!.ToJsonString().ShouldBe("""["Deliver"]""");
    }

    [Fact]
    public async Task Tracks_an_order_by_number_and_email_like_the_procedure()
    {
        var reply = await GetAsync("/api/v1/orders/track?orderNumber=%20lec-0001%20&email=%20CLIENTE@Lecturas.TEST%20", null);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var row = (await database.QueryAsync("EXEC dbo.SP_Orders_Track @OrderNumber = N'LEC-0001', @Email = N'cliente@lecturas.test'"))[0];
        ShouldBeSame(reply.Body!, Oracle.Row(row, "History"));
        reply.Body!["history"]!.AsArray().Count.ShouldBe(4);
        var text = reply.Body.ToJsonString();
        text.ShouldContain("PaymentUnderReview");
        text.ShouldContain("PaymentRejected");
        // El rastreo es público: nada de quién compró ni adónde va
        text.ShouldNotContain("cliente@lecturas.test");
        text.ShouldNotContain("6a avenida");
    }

    [Theory]
    [InlineData("/api/v1/orders/track?orderNumber=LEC-0001&email=otro@lecturas.test")]
    [InlineData("/api/v1/orders/track?orderNumber=LEC-9999&email=cliente@lecturas.test")]
    public async Task Answers_the_same_for_a_wrong_email_and_for_a_number_that_does_not_exist(string path)
    {
        var reply = await GetAsync(path, null);

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
        reply.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Order not found.");
    }

    [Fact]
    public async Task Hides_the_order_of_another_customer_like_one_that_does_not_exist()
    {
        (await GetAsync($"/api/v1/orders/{_foreign}", Token(_customer, "Customer"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync("/api/v1/orders/999999", Token(_customer, "Customer"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync("/api/v1/orders", Token(_other, "Customer"))).Body!["total"]!.GetValue<int>().ShouldBe(1);
    }

    [Theory]
    [InlineData("/api/v1/orders/abc", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/orders/0", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/orders?status=9", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/orders?size=101", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/orders?from=2026-02-02T00:00:00Z&to=2026-02-01T00:00:00Z", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/orders/track?orderNumber=LEC-0001", null, HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/orders", null, HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/admin/orders", "Customer", HttpStatusCode.Forbidden)]
    [InlineData("/api/v1/orders", "Operator", HttpStatusCode.Forbidden)]
    public async Task Refuses_bad_input_and_the_wrong_caller(string path, string? role, HttpStatusCode expected)
    {
        var actor = role == "Operator" ? _operator : _customer;

        var reply = await GetAsync(path, role is null ? null : Token(actor, role));

        reply.Status.ShouldBe(expected);
    }

    private static string Token(int user, string role) => TestTokens.Sign(subject: user.ToString(CultureInfo.InvariantCulture), role: role);

    private Task<ApiResponse> GetAsync(string path, string? token) => ApiClient.GetAsync(database, path, token);

    private async Task<int> UserAsync(string name) =>
        (int)(await database.QueryAsync($"SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'{name}@lecturas.test'"))[0]["Id"]!;

    private async Task<int> OrderAsync(string number) =>
        (int)(await database.QueryAsync($"SELECT IDOrder AS Id FROM dbo.Orders WHERE OrderNumber = N'{number}'"))[0]["Id"]!;

    private async Task ShouldMatchListAsync(JsonNode actual, string procedure)
    {
        var rows = await database.QueryAsync(procedure);
        ShouldBeSame(actual["items"]!, Oracle.Rows(rows));
        actual["total"]!.GetValue<int>().ShouldBe(rows.Count == 0 ? 0 : (int)rows[0]["TotalCount"]!);
    }

    private async Task ShouldMatchDetailAsync(JsonNode actual, int actor, bool asStaff, int order)
    {
        var row = (await database.QueryAsync(
            $"EXEC dbo.SP_Orders_GetDetail @IDActor = {actor}, @AsStaff = {(asStaff ? 1 : 0)}, @IDOrder = {order}"))[0];
        ShouldBeSame(actual, Oracle.Row(row, "Lines", "History", "AllowedActions", "OperatorOnlyActions"));
    }

    private static void ShouldBeSame(JsonNode actual, JsonNode expected) =>
        Oracle.SameJson(Instants(actual), Instants(expected)).ShouldBeTrue($"{actual.ToJsonString()} != {expected.ToJsonString()}");

    // FOR JSON escribe las fechas sin zona y sin los milisegundos en cero: se comparan como instantes
    private static JsonNode? Instants(JsonNode? node, string key = "") => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(pair => KeyValuePair.Create(pair.Key, Instants(pair.Value, pair.Key)))),
        JsonArray array => new JsonArray([.. array.Select(item => Instants(item))]),
        JsonValue value when key.EndsWith("At", StringComparison.Ordinal) && value.TryGetValue<string>(out var text) =>
            JsonValue.Create(DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
                .ToString("O", CultureInfo.InvariantCulture)),
        _ => node?.DeepClone(),
    };
}
