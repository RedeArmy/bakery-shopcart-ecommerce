using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las lecturas de pagos comparadas con los procedimientos que reemplazan, que la base de pruebas conserva como referencia:
/// SP_Payments_GetByOrder, SP_Payments_ListPendingDeposits, SP_Payments_ListCash, SP_Refunds_List y SP_BankAccounts_List.
/// </summary>
[Trait("Category", "Database")]
public sealed class PaymentReadsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 3, 2, 9, 5, 0, TimeSpan.Zero));

    // cspell:disable
    private const string Cleanup = """
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'PAG-%';
        DECLARE @payments TABLE (IDPayment INT PRIMARY KEY);
        INSERT @payments SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Refunds WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.PaymentProofs WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.PaymentDeposits WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.Payments WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.BankAccounts WHERE BankName LIKE N'Prueba pagos%';
        DELETE FROM dbo.Users WHERE Email LIKE N'%@cobros.test';
        """;

    private int _customer;
    private int _other;
    private int _operator;
    private int _administrator;
    private int _deposit;
    private int _cash;
    private int _foreign;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES
              (1, N'cliente@cobros.test', N'x', N'Cliente cobros'), (1, N'otro@cobros.test', N'x', N'Otra persona'),
              (2, N'operador@cobros.test', N'x', N'Operador cobros'), (3, N'admin@cobros.test', N'x', N'Admin cobros');
            INSERT dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName, Instructions, IsActive) VALUES
              (N'Prueba pagos banco', N'Checking', N'100-1', N'Panadería', N'Indique el pedido', 1),
              (N'Prueba pagos cerrado', N'Savings', N'100-2', N'Panadería', NULL, 0);

            DECLARE @customer INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@cobros.test');
            DECLARE @other INT = (SELECT IDUser FROM dbo.Users WHERE Email = N'otro@cobros.test');
            DECLARE @account INT = (SELECT IDBankAccount FROM dbo.BankAccounts WHERE BankName = N'Prueba pagos banco');

            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt)
            SELECT number, buyer, 1, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', day, total, 0, 0, total, total, 0, '2026-03-01T10:00:00'
            FROM (VALUES (N'PAG-0001', @customer, CAST('2026-05-01' AS DATE), 250.00), (N'PAG-0002', @customer, '2026-05-02', 100.50),
                         (N'PAG-0003', @other, '2026-05-03', 75.00), (N'PAG-0004', @other, '2026-05-04', 80.00)) AS o(number, buyer, day, total);

            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt, ResolvedAt)
            SELECT o.IDOrder, p.method, p.status, o.Total, p.reference, p.expires, p.created, p.resolved
            FROM (VALUES
              (N'PAG-0001', 2, 4, N'PAG-pay-1', CAST('2030-01-01' AS DATETIME2(3)), CAST('2026-03-01T10:00:00.120' AS DATETIME2(3)), CAST('2026-03-01T12:00:00.340' AS DATETIME2(3))),
              (N'PAG-0001', 2, 2, N'PAG-pay-2', '2030-01-02', '2026-03-01T13:00:00.560', NULL),
              (N'PAG-0004', 2, 2, N'PAG-pay-3', '2030-01-03', '2026-03-01T14:00:00.780', NULL)) AS p(number, method, status, reference, expires, created, resolved)
            JOIN dbo.Orders AS o ON o.OrderNumber = p.number;
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
            SELECT o.IDOrder, m.IDPaymentMethod, p.status, o.Total, p.reference, p.expires, '2026-03-01T15:00:00.900'
            FROM (VALUES (N'PAG-0002', 1, N'PAG-pay-4', CAST('2030-02-02' AS DATETIME2(3))), (N'PAG-0003', 1, N'PAG-pay-5', '2030-02-01'),
                         (N'PAG-0004', 3, N'PAG-pay-6', '2030-02-03')) AS p(number, status, reference, expires)
            JOIN dbo.Orders AS o ON o.OrderNumber = p.number
            CROSS JOIN (SELECT TOP (1) IDPaymentMethod FROM dbo.PaymentMethods WHERE Kind = N'Cash' ORDER BY IDPaymentMethod) AS m;

            INSERT dbo.PaymentDeposits (IDPayment, IDBankAccount, ReferenceNumber, DepositDate, DepositedAmount, IsCurrent, RejectionReason, ReviewedAt)
            SELECT IDPayment, @account, N'PAG-REF-1', '2026-03-01', 249.00, 0, N'Monto distinto', '2026-03-01T12:00:00.340' FROM dbo.Payments WHERE IdempotencyKey = N'PAG-pay-1';
            INSERT dbo.PaymentDeposits (IDPayment, IDBankAccount, ReferenceNumber, DepositDate, DepositedAmount)
            SELECT IDPayment, @account, N'PAG-REF-2', '2026-03-01', 250.00 FROM dbo.Payments WHERE IdempotencyKey = N'PAG-pay-2';
            INSERT dbo.PaymentDeposits (IDPayment) SELECT IDPayment FROM dbo.Payments WHERE IdempotencyKey = N'PAG-pay-3';

            INSERT dbo.PaymentProofs (IDPayment, OriginalFileName, StorageKey, MimeType, SizeBytes, Sha256Hash, IDUser, UploadedAt)
            SELECT p.IDPayment, f.name, f.storage, N'image/png', f.size, REPLICATE('a', 64), @customer, f.uploaded
            FROM dbo.Payments AS p
            CROSS JOIN (VALUES (N'primero.png', N'PAG-proof-1', 10, CAST('2026-03-01T13:30:00.111' AS DATETIME2(3))),
                               (N'segundo.png', N'PAG-proof-2', 20, '2026-03-01T13:59:00.222')) AS f(name, storage, size, uploaded)
            WHERE p.IdempotencyKey = N'PAG-pay-2';

            INSERT dbo.Refunds (IDPayment, Amount, Reason, Status, ExternalReference, CreatedAt, ProcessedAt)
            SELECT IDPayment, 100.00, N'Devolución', N'Pending', NULL, '2026-03-02T08:00:00.100', NULL FROM dbo.Payments WHERE IdempotencyKey = N'PAG-pay-6';
            INSERT dbo.Refunds (IDPayment, Amount, Reason, Status, ExternalReference, CreatedAt, ProcessedAt)
            SELECT IDPayment, 0.50, N'Pago tardío', N'Processed', N'TRF-9', '2026-03-02T07:00:00.200', '2026-03-02T09:00:00.300'
            FROM dbo.Payments WHERE IdempotencyKey = N'PAG-pay-6';
            """);

        _customer = await UserAsync("cliente");
        _other = await UserAsync("otro");
        _operator = await UserAsync("operador");
        _administrator = await UserAsync("admin");
        _deposit = await OrderAsync("PAG-0001");
        _cash = await OrderAsync("PAG-0002");
        _foreign = await OrderAsync("PAG-0004");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Fact]
    public async Task Shows_the_payment_attempts_of_an_own_order_like_the_procedure()
    {
        foreach (var order in new[] { _deposit, _cash })
        {
            var path = $"/api/v1/orders/{order}/payment";
            var reply = await GetAsync(path, Token(_customer, "Customer"));

            reply.Status.ShouldBe(HttpStatusCode.OK);
            await ShouldMatchRowsAsync(reply.Body!, $"EXEC dbo.SP_Payments_GetByOrder @IDActor = {_customer}, @AsStaff = 0, @IDOrder = {order}", "Proofs");
            ShouldFulfilTheContract(path, reply);
        }

        var attempts = (await GetAsync($"/api/v1/orders/{_deposit}/payment", Token(_customer, "Customer"))).Body!.AsArray();
        attempts.Count.ShouldBe(2);
        attempts[0]!["proofs"]!.AsArray().Count.ShouldBe(2);
        attempts[0]!["attemptsRejected"]!.GetValue<int>().ShouldBe(1);
    }

    [Fact]
    public async Task Shows_the_payment_attempts_of_any_order_to_the_staff()
    {
        var path = $"/api/v1/admin/orders/{_foreign}/payment";

        var reply = await GetAsync(path, Token(_operator, "Operator"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchRowsAsync(reply.Body!, $"EXEC dbo.SP_Payments_GetByOrder @IDActor = {_operator}, @AsStaff = 1, @IDOrder = {_foreign}", "Proofs");
        ShouldFulfilTheContract(path, reply);
    }

    [Fact]
    public async Task Hides_the_payments_of_another_customer_like_those_of_an_order_that_does_not_exist()
    {
        (await GetAsync($"/api/v1/orders/{_foreign}/payment", Token(_customer, "Customer"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync("/api/v1/orders/999999/payment", Token(_customer, "Customer"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync($"/api/v1/orders/{_foreign}/payment", Token(_other, "Customer"))).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Shows_only_the_active_bank_accounts_to_whoever_pays()
    {
        var reply = await GetAsync("/api/v1/bank-accounts", Token(_customer, "Customer"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchRowsAsync(reply.Body!, "EXEC dbo.SP_BankAccounts_List");
        ShouldFulfilTheContract("/api/v1/bank-accounts", reply);
        var names = reply.Body!.AsArray().Select(account => account!["bankName"]!.GetValue<string>()).ToList();
        names.ShouldContain("Prueba pagos banco");
        names.ShouldNotContain("Prueba pagos cerrado");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("?status=Rejected", ", @IDPaymentStatus = 4")]
    [InlineData("?status=UnderReview&size=1&page=2", ", @PageNumber = 2, @PageSize = 1")]
    [InlineData("?search=PAG-", ", @Search = N'PAG-'")]
    [InlineData("?search=Otra%20persona", ", @Search = N'Otra persona'")]
    [InlineData("?search=otro@cobros&size=1", ", @Search = N'otro@cobros', @PageSize = 1")]
    [InlineData("?search=PAG-&status=Rejected", ", @Search = N'PAG-', @IDPaymentStatus = 4")]
    [InlineData("?from=2026-03-01T13:00:00Z&to=2026-03-01T14:00:00Z", ", @From = '2026-03-01T13:00:00', @To = '2026-03-01T14:00:00'")]
    [InlineData("?search=nadie@cobros", ", @Search = N'nadie@cobros'")]
    public async Task Lists_the_deposit_queue_like_the_procedure(string query, string arguments)
    {
        var reply = await ApiClient.GetAsync(database, $"/api/v1/admin/payments/deposits{query}", Token(_operator, "Operator"), Clock);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        ShouldFulfilTheContract("/api/v1/admin/payments/deposits", reply);
        // El número de cuenta es posterior al procedimiento retirado: se comprueba en PaymentWritesTests
        foreach (var item in reply.Body!["items"]!.AsArray())
        {
            item!.AsObject().Remove("accountNumber").ShouldBeTrue();
        }

        await ShouldMatchPageAsync(reply.Body, $"EXEC dbo.SP_Payments_ListPendingDeposits @Now = '2026-03-02T09:05:00'{arguments}");
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("?status=Approved", ", @IDPaymentStatus = 3")]
    [InlineData("?status=Expired", ", @IDPaymentStatus = 6")]
    [InlineData("?size=1&page=2", ", @PageNumber = 2, @PageSize = 1")]
    [InlineData("?search=PAG-", ", @Search = N'PAG-'")]
    [InlineData("?search=Otra&status=Approved", ", @Search = N'Otra', @IDPaymentStatus = 3")]
    public async Task Lists_the_cash_payments_like_the_procedure(string query, string arguments)
    {
        var reply = await GetAsync($"/api/v1/admin/payments/cash{query}", Token(_operator, "Operator"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchPageAsync(reply.Body!, $"EXEC dbo.SP_Payments_ListCash {arguments.TrimStart(',')}");
        ShouldFulfilTheContract("/api/v1/admin/payments/cash", reply);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("?status=Pending", "@Status = N'Pending'")]
    [InlineData("?status=Processed&limit=1", "@Status = N'Processed', @Limit = 1")]
    public async Task Lists_the_refunds_like_the_procedure(string query, string arguments)
    {
        var reply = await GetAsync($"/api/v1/admin/refunds{query}", Token(_administrator, "Administrator"));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        await ShouldMatchRowsAsync(reply.Body!, $"EXEC dbo.SP_Refunds_List {arguments}");
        reply.Body!.AsArray().ShouldNotBeEmpty();
        ShouldFulfilTheContract("/api/v1/admin/refunds", reply);
    }

    [Theory]
    [InlineData("/api/v1/orders/abc/payment", "Customer", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/payments/deposits?status=Nope", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/payments/deposits?size=101", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/payments/deposits?from=2026-02-02T00:00:00Z&to=2026-02-01T00:00:00Z", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/payments/cash?status=Rejected", "Operator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/refunds?limit=501", "Administrator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/admin/refunds?status=Open", "Administrator", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/bank-accounts", null, HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/bank-accounts", "Operator", HttpStatusCode.Forbidden)]
    [InlineData("/api/v1/admin/payments/deposits", "Customer", HttpStatusCode.Forbidden)]
    [InlineData("/api/v1/admin/payments/cash", "Customer", HttpStatusCode.Forbidden)]
    [InlineData("/api/v1/admin/orders/1/payment", "Customer", HttpStatusCode.Forbidden)]
    [InlineData("/api/v1/admin/refunds", "Operator", HttpStatusCode.Forbidden)]
    public async Task Refuses_bad_input_and_the_wrong_caller(string path, string? role, HttpStatusCode expected)
    {
        var actor = role switch { "Operator" => _operator, "Administrator" => _administrator, _ => _customer };

        var reply = await GetAsync(path, role is null ? null : Token(actor, role));

        reply.Status.ShouldBe(expected);
    }

    [Theory]
    [InlineData("SELECT IDPayment, IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, ExpiresAt, CreatedAt, ResolvedAt FROM dbo.Payments")]
    [InlineData("SELECT IDPaymentMethod, Code, Kind FROM dbo.PaymentMethods")]
    [InlineData("SELECT IDPayment, IDBankAccount, ReferenceNumber, DepositDate, DepositedAmount, IsCurrent, RejectionReason, ReviewedAt FROM dbo.PaymentDeposits")]
    [InlineData("SELECT IDPaymentProof, IDPayment, OriginalFileName, MimeType, SizeBytes, UploadedAt FROM dbo.PaymentProofs")]
    [InlineData("SELECT * FROM dbo.Refunds")]
    [InlineData("SELECT * FROM dbo.BankAccounts")]
    public async Task The_application_account_reads_what_the_payment_screens_show(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    // Desde que .NET sirve las descargas lee la clave de cada archivo (V0063); un comprobante registrado sigue sin poder cambiarse
    [Theory]
    [InlineData("UPDATE dbo.PaymentProofs SET StorageKey = StorageKey WHERE 1 = 0")]
    [InlineData("DELETE FROM dbo.PaymentProofs WHERE 1 = 0")]
    public async Task The_application_account_cannot_change_a_registered_proof(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");

    private static string Token(int user, string role) => TestTokens.Sign(subject: user.ToString(CultureInfo.InvariantCulture), role: role);

    private Task<ApiResponse> GetAsync(string path, string? token) => ApiClient.GetAsync(database, path, token);

    private static void ShouldFulfilTheContract(string path, ApiResponse reply) =>
        OpenApiContract.Load().Check("GET", path, (int)reply.Status, reply.Body).ShouldBeEmpty();

    private async Task ShouldMatchRowsAsync(JsonNode actual, string procedure, params string[] jsonColumns) =>
        ShouldBeSame(actual, Oracle.Rows(await database.QueryAsync(procedure), jsonColumns));

    private async Task ShouldMatchPageAsync(JsonNode actual, string procedure)
    {
        var rows = await database.QueryAsync(procedure);
        ShouldBeSame(actual["items"]!, Oracle.Rows(rows));
        actual["total"]!.GetValue<int>().ShouldBe(rows.Count == 0 ? 0 : (int)rows[0]["TotalCount"]!);
    }

    private static void ShouldBeSame(JsonNode actual, JsonNode expected) =>
        Oracle.SameJson(Instants(actual), Instants(expected)).ShouldBeTrue($"{actual.ToJsonString()} != {expected.ToJsonString()}");

    // Los instantes dentro de FOR JSON PATH salen de SQL Server sin zona; la API los escribe con ella
    private static JsonNode? Instants(JsonNode? node, string key = "") => node switch
    {
        JsonObject obj => new JsonObject(obj.Select(pair => KeyValuePair.Create(pair.Key, Instants(pair.Value, pair.Key)))),
        JsonArray array => new JsonArray([.. array.Select(item => Instants(item))]),
        JsonValue value when key.EndsWith("At", StringComparison.Ordinal) && value.TryGetValue<string>(out var text) =>
            JsonValue.Create(DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
                .ToString("O", CultureInfo.InvariantCulture)),
        _ => node?.DeepClone(),
    };

    private async Task<int> UserAsync(string name) =>
        (int)(await database.QueryAsync($"SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'{name}@cobros.test'"))[0]["Id"]!;

    private async Task<int> OrderAsync(string number) =>
        (int)(await database.QueryAsync($"SELECT IDOrder AS Id FROM dbo.Orders WHERE OrderNumber = N'{number}'"))[0]["Id"]!;
}
