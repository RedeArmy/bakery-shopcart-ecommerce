using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Aprobar y rechazar depósitos y confirmar efectivo. Lo que escribe .NET se compara con lo que escriben los procedimientos, que la base
/// de pruebas conserva como referencia, sobre dos pedidos iguales.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class PaymentReviewTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    // cspell:disable
    private const string Cleanup = """
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE OrderNumber LIKE N'REV-%';
        DECLARE @payments TABLE (IDPayment INT PRIMARY KEY);
        INSERT @payments SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DISABLE TRIGGER dbo.TR_FinancialMovements_Immutable ON dbo.FinancialMovements;
        DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DISABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DISABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.FinancialMovements WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.PaymentStatusHistory WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.OrderStatusHistory WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.InventoryMovements WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        ENABLE TRIGGER dbo.TR_FinancialMovements_Immutable ON dbo.FinancialMovements;
        ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        ENABLE TRIGGER dbo.TR_InventoryMovements_Immutable ON dbo.InventoryMovements;
        DELETE FROM dbo.ReceivedWebhooks WHERE Provider = N'Recurrente';
        DELETE FROM dbo.Refunds WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.PaymentDeposits WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DELETE FROM dbo.Payments WHERE IDPayment IN (SELECT IDPayment FROM @payments);
        DECLARE @reservations TABLE (IDReservation INT PRIMARY KEY);
        INSERT @reservations SELECT IDReservation FROM dbo.Reservations
          WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@revision.test');
        DELETE FROM dbo.ReservationLines WHERE IDReservation IN (SELECT IDReservation FROM @reservations);
        DELETE FROM dbo.Reservations WHERE IDReservation IN (SELECT IDReservation FROM @reservations);
        DELETE FROM dbo.CouponUsages WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@revision.test');
        DELETE FROM dbo.OrderLines WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Coupons WHERE Code LIKE N'REV%';
        """;

    private const string Deposit = "Deposit";
    private const string Cash = "Cash";

    private int _customer;
    private int _operator;
    private int _administrator;
    private int _inactive;
    private int _unit;
    private int _pack;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        foreach (var (role, name, active) in new[] { (1, "cliente", 1), (2, "operador", 1), (2, "inactivo", 0), (3, "administrador", 1) })
        {
            await database.ExecuteAsync($"""
                IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'{name}@revision.test')
                  INSERT dbo.Users (IDRole, Email, PasswordHash, FullName, IsActive) VALUES ({role}, N'{name}@revision.test', N'x', N'Revision {name}', {active});
                """);
        }

        var suffix = Guid.NewGuid().ToString("N")[..12];
        await database.ExecuteAsync($"""
            INSERT dbo.Categories (Name) VALUES (N'Prueba rev {suffix}');
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (SCOPE_IDENTITY(), N'Prueba rev {suffix}', 0);
            DECLARE @product INT = SCOPE_IDENTITY();
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (@product, N'REV-{suffix}', 10.00, 1000);
            INSERT dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant) VALUES (@product, N'REV-{suffix}-6', 50.00, 6, SCOPE_IDENTITY());
            """);
        _customer = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'cliente@revision.test'");
        _operator = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'operador@revision.test'");
        _inactive = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'inactivo@revision.test'");
        _administrator = await NumberAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'administrador@revision.test'");
        _unit = await NumberAsync($"SELECT IDVariant FROM dbo.Variants WHERE SKU = N'REV-{suffix}'");
        _pack = await NumberAsync($"SELECT IDVariant FROM dbo.Variants WHERE SKU = N'REV-{suffix}-6'");
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Theory]
    [InlineData(Deposit, "approve", "170.00", 0, "Approved")]
    [InlineData(Deposit, "approve", "169.00", 0, "RejectedAmountMismatch")]
    [InlineData(Deposit, "approve", "169.00", 2, "RejectedAmountMismatch")]
    [InlineData(Deposit, "reject", "170.00", 0, "Rejected")]
    [InlineData(Deposit, "reject", "170.00", 2, "RejectedOrderCancelled")]
    [InlineData(Cash, "confirm-cash", null, 0, "Approved")]
    public async Task Resolves_a_payment_like_the_procedure(string kind, string action, string? deposited, int rejections, string outcome)
    {
        var reference = await OrderAsync(kind, deposited, rejections);
        var subject = await OrderAsync(kind, deposited, rejections);
        await database.ExecuteAsync(action switch
        {
            "approve" => $"EXEC dbo.SP_Payments_ApproveDeposit @IDActor = {_operator}, @IDPayment = {reference.Payment}",
            "reject" => $"EXEC dbo.SP_Payments_RejectDeposit @IDActor = {_operator}, @IDPayment = {reference.Payment}, @Reason = N'  No se lee  '",
            _ => $"EXEC dbo.SP_Payments_ConfirmCash @IDActor = {_operator}, @IDPayment = {reference.Payment}",
        });
        var before = await StockAsync();

        var reply = await ReviewAsync(subject.Payment, action);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", $"/api/v1/admin/payments/{subject.Payment}/{action}", 200, reply.Body).ShouldBeEmpty();
        Outcome(reply).ShouldBe(outcome);
        (await SnapshotAsync(subject)).ShouldBe(await SnapshotAsync(reference));
        var after = await StockAsync();
        var (onHand, reserved) = outcome switch
        {
            "Approved" => (-20, -20),
            "RejectedOrderCancelled" => (0, -20),
            _ when rejections == 2 => (0, -20),
            _ => (0, 0),
        };
        (after.OnHand - before.OnHand, after.Reserved - before.Reserved).ShouldBe((onHand, reserved));
    }

    [Theory]
    [InlineData(Deposit, "approve", "AlreadyApproved")]
    [InlineData(Deposit, "reject", "AlreadyRejected")]
    [InlineData(Cash, "confirm-cash", "AlreadyApproved")]
    public async Task Changes_nothing_the_second_time(string kind, string action, string outcome)
    {
        var order = await OrderAsync(kind, "170.00");
        await ReviewAsync(order.Payment, action);
        var first = await SnapshotAsync(order);

        var reply = await ReviewAsync(order.Payment, action);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        Outcome(reply).ShouldBe(outcome);
        (await SnapshotAsync(order)).ShouldBe(first);
    }

    [Theory]
    [InlineData(Deposit, "confirm-cash", null, HttpStatusCode.NotFound, "NOT_FOUND", "Payment not found.")]
    [InlineData(Cash, "approve", null, HttpStatusCode.NotFound, "NOT_FOUND", "Payment not found.")]
    [InlineData(Cash, "reject", null, HttpStatusCode.NotFound, "NOT_FOUND", "Payment not found.")]
    [InlineData(Deposit, "approve", "UPDATE dbo.Payments SET IDPaymentStatus = 4 WHERE IDPayment = {0}", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The deposit was already rejected.")]
    [InlineData(Cash, "confirm-cash", "UPDATE dbo.Payments SET IDPaymentStatus = 6 WHERE IDPayment = {0}", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The cash payment is no longer pending.")]
    [InlineData(Cash, "confirm-cash", "UPDATE dbo.Reservations SET Status = N'Released' WHERE IDOrder = (SELECT IDOrder FROM dbo.Payments WHERE IDPayment = {0})", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The reservation of the order is no longer active.")]
    [InlineData(Cash, "confirm-cash", "UPDATE dbo.Orders SET IDOrderStatus = 6 WHERE IDOrder = (SELECT IDOrder FROM dbo.Payments WHERE IDPayment = {0})", HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The order is not pending payment.")]
    public async Task Refuses_what_the_payment_does_not_admit(string kind, string action, string? arrange, HttpStatusCode status, string code, string message)
    {
        var order = await OrderAsync(kind, "170.00");
        if (arrange is not null)
        {
            await database.ExecuteAsync(string.Format(CultureInfo.InvariantCulture, arrange, order.Payment));
        }

        var before = await SnapshotAsync(order);

        var reply = await ReviewAsync(order.Payment, action);

        reply.Status.ShouldBe(status);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
        reply.Body["error"]!["message"]!.GetValue<string>().ShouldBe(message);
        (await SnapshotAsync(order)).ShouldBe(before);
    }

    [Fact]
    public async Task Refuses_an_account_that_was_deactivated_and_a_customer()
    {
        var order = await OrderAsync(Deposit, "170.00");

        var inactive = await ReviewAsync(order.Payment, "approve", _inactive);
        var customer = await ReviewAsync(order.Payment, "approve", _customer, "Customer");
        // Un token que dice ser de operador sobre una cuenta que en la base no lo es
        var demoted = await ReviewAsync(order.Payment, "approve", _customer);
        var withoutReason = await ReviewAsync(order.Payment, "reject", body: "{\"reason\":\"  \"}");

        inactive.Status.ShouldBe(HttpStatusCode.Unauthorized);
        demoted.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        customer.Status.ShouldBe(HttpStatusCode.Forbidden);
        withoutReason.Status.ShouldBe(HttpStatusCode.BadRequest);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {order.Payment}")).ShouldBe(2);
    }

    [Theory]
    [InlineData("approve", "approve")]
    [InlineData("approve", "reject")]
    [InlineData("reject", "reject")]
    public async Task Resolves_a_payment_once_when_two_people_act_at_once(string first, string second)
    {
        var order = await OrderAsync(Deposit, "170.00");
        var before = await StockAsync();

        var replies = await Task.WhenAll(ReviewAsync(order.Payment, first), ReviewAsync(order.Payment, second));

        replies.Count(reply => reply.Status == HttpStatusCode.OK && Outcome(reply) is "Approved" or "Rejected").ShouldBe(1);
        var status = await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {order.Payment}");
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDOrder = {order.Id}")).ShouldBe(status == 3 ? 1 : 0);
        (before.OnHand - (await StockAsync()).OnHand).ShouldBe(status == 3 ? 20 : 0);
    }

    // Cancelar toma primero el pedido y después sus pagos: si la revisión lo hiciera al revés, las dos se esperarían en círculo. La otra
    // sesión no sigue hasta ver que la revisión está detenida por su bloqueo, y con prioridad baja sería ella la elegida como víctima
    [Theory]
    [InlineData(Cash, "confirm-cash", 0, "The cash payment is no longer pending.")]
    [InlineData(Deposit, "approve", 0, "The deposit has no proof under review.")]
    // El rechazo solo toca el pedido cuando es el último y lo cancela
    [InlineData(Deposit, "reject", 2, "Only a deposit under review can be rejected.")]
    public async Task Waits_for_a_cancellation_of_the_order_instead_of_deadlocking_with_it(string kind, string action, int rejections, string message)
    {
        var order = await OrderAsync(kind, "170.00", rejections);
        var cancellation = database.ExecuteAsync($"""
            SET DEADLOCK_PRIORITY LOW;
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @locked INT = (SELECT IDOrder FROM dbo.Orders WITH (UPDLOCK, ROWLOCK) WHERE IDOrder = {order.Id}), @tries INT = 0;
            EXEC sys.sp_getapplock @Resource = N'prueba-rev-{order.Id}', @LockMode = N'Exclusive';
            WHILE NOT EXISTS (SELECT 1 FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID)
            BEGIN
              SET @tries += 1;
              IF @tries > 600 THROW 51000, 'The review never waited for the order.', 1;
              WAITFOR DELAY '00:00:00.050';
            END;
            EXEC dbo.SP_Orders_CancelPending @IDOrder = {order.Id}, @OpenPaymentStatus = 8, @Reason = N'prueba', @Source = N'Customer';
            COMMIT TRANSACTION;
            """);
        while (await NumberAsync($"SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' AND resource_description LIKE N'%prueba-rev-{order.Id}%'") == 0
               && !cancellation.IsCompleted)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        var reply = await ReviewAsync(order.Payment, action);

        await cancellation;
        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        reply.Body!["error"]!["message"]!.GetValue<string>().ShouldBe(message);
        (await NumberAsync($"SELECT IDPaymentStatus FROM dbo.Payments WHERE IDPayment = {order.Payment}")).ShouldBe(8);
    }

    // Las sentencias de la revisión con la cuenta de la aplicación: sin las concesiones de V0064 fallarían
    [Theory]
    [InlineData("UPDATE dbo.Payments SET IDPaymentStatus = 3, ResolvedAt = SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("UPDATE dbo.PaymentDeposits SET IsCurrent = 0, RejectionReason = N'a', IDReviewerUser = 1, ReviewedAt = SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Orders SET IDOrderStatus = 2, PaidAt = SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("INSERT dbo.FinancialMovements (IDOrder, IDPayment, Type, Amount, IDUser, CreatedAt) SELECT IDOrder, IDPayment, N'Charge', 1, 1, SYSUTCDATETIME() FROM dbo.Payments WHERE 1 = 0")]
    [InlineData("SELECT p.IDOrder, p.Amount, m.Kind FROM dbo.Payments AS p WITH (UPDLOCK, ROWLOCK, INDEX(PK_Payments)) JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod WHERE 1 = 0")]
    [InlineData("SELECT DepositedAmount FROM dbo.PaymentDeposits WHERE 1 = 0")]
    [InlineData("SELECT v.IDStockHolder, l.Quantity, v.UnitsPerPack FROM dbo.OrderLines AS l WITH (INDEX(IX_OrderLines_Order)) JOIN dbo.Variants AS v ON v.IDVariant = l.IDVariant WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Variants SET OnHandStock = 0, ReservedStock = ReservedStock - 1 WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Reservations SET Status = N'Consumed', ExpiresAt = SYSUTCDATETIME() WHERE IDOrder = 0")]
    public async Task The_application_account_can_run_the_review(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Fact]
    public async Task The_application_account_cannot_change_the_money_ledger() =>
        (await database.AsApplicationAsync("UPDATE dbo.FinancialMovements SET Amount = Amount WHERE 1 = 0")).ShouldNotBeNull().ShouldContain("denied");

    private static string Outcome(ApiWriteResponse reply) => reply.Body!["outcome"]?.GetValue<string>() ?? reply.Body.ToJsonString();

    private Task<ApiWriteResponse> ReviewAsync(int payment, string action, int? actor = null, string role = "Operator", string? body = null) =>
        ApiClient.SendAsync(
            database,
            HttpMethod.Post,
            $"/api/v1/admin/payments/{payment}/{action}",
            TestTokens.Sign(role, (actor ?? _operator).ToString(CultureInfo.InvariantCulture)),
            body ?? (action == "reject" ? new JsonObject { ["reason"] = "  No se lee  " }.ToJsonString() : null),
            $"prueba-rev-{Guid.NewGuid():N}");

    /// <summary>Un pedido pendiente de dos unidades sueltas y tres paquetes de seis, con su reserva y su pago abierto.</summary>
    private async Task<(int Id, int Payment)> OrderAsync(string kind, string? deposited, int rejections = 0)
    {
        var number = $"REV-{Guid.NewGuid():N}"[..20];
        await database.ExecuteAsync($"""
            DECLARE @method TINYINT = (SELECT MIN(IDPaymentMethod) FROM dbo.PaymentMethods WHERE Kind = N'{kind}');
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat)
            VALUES (N'{number}', {_customer}, 1, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', '2030-05-01', 170.00, 0, 0, 170.00, 151.79, 18.21);
            DECLARE @order INT = SCOPE_IDENTITY();
            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, ReturnedQuantity)
            SELECT @order, v.IDVariant, p.IDCategory, v.SKU, N'Pan', N'', IIF(v.IDVariant = {_unit}, 2, 3), v.Price, 0, v.Price * IIF(v.IDVariant = {_unit}, 2, 3), 0
            FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct WHERE v.IDVariant IN ({_unit}, {_pack});
            DECLARE @attempt INT = 0;
            WHILE @attempt < {rejections}
            BEGIN
              INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
              VALUES (@order, @method, 4, 170.00, CONCAT(N'{number}-', @attempt), '2030-01-01');
              SET @attempt += 1;
            END;
            INSERT dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt)
            VALUES (@order, @method, {(kind == Deposit ? 2 : 1)}, 170.00, N'{number}', '2030-01-01');
            IF N'{kind}' = N'Deposit'
              INSERT dbo.PaymentDeposits (IDPayment, ReferenceNumber, DepositDate, DepositedAmount) VALUES (SCOPE_IDENTITY(), N'{number}', '2026-03-01', {deposited ?? "NULL"});
            DECLARE @cart INT;
            INSERT dbo.Carts (IDUser, Status) VALUES ({_customer}, N'Converted');
            SET @cart = SCOPE_IDENTITY();
            INSERT dbo.Reservations (IDCart, IDUser, IDOrder, Status, ExpiresAt) VALUES (@cart, {_customer}, @order, N'Active', DATEADD(MINUTE, 5, SYSUTCDATETIME()));
            INSERT dbo.ReservationLines (IDReservation, IDVariant, Quantity) SELECT SCOPE_IDENTITY(), IDVariant, Quantity FROM dbo.OrderLines WHERE IDOrder = @order;
            UPDATE dbo.Variants SET ReservedStock = ReservedStock + 20 WHERE IDVariant = {_unit};
            """);
        var order = await NumberAsync($"SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'{number}'");
        return (order, await NumberAsync($"SELECT MAX(IDPayment) FROM dbo.Payments WHERE IDOrder = {order}"));
    }

    private async Task<(int OnHand, int Reserved)> StockAsync() =>
        (await NumberAsync($"SELECT OnHandStock FROM dbo.Variants WHERE IDVariant = {_unit}"),
         await NumberAsync($"SELECT ReservedStock FROM dbo.Variants WHERE IDVariant = {_unit}"));

    // Lo que deja un cambio, sin lo que distingue a un pedido de su gemelo (identificadores, número y hora)
    private async Task<string> SnapshotAsync((int Id, int Payment) order)
    {
        var rows = await database.QueryAsync($"""
            SELECT Line = CONCAT(N'order ', IDOrderStatus, N' paid ', IIF(PaidAt IS NULL, 0, 1)) FROM dbo.Orders WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'payment ', IDPaymentStatus, N' resolved ', IIF(ResolvedAt IS NULL, 0, 1)) FROM dbo.Payments WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'deposit ', d.IsCurrent, N' ', d.IDReviewerUser, N' ', IIF(d.ReviewedAt IS NULL, 0, 1), N' [', d.RejectionReason, N']')
                      FROM dbo.PaymentDeposits AS d WHERE d.IDPayment = {order.Payment}
            UNION ALL SELECT CONCAT(N'history ', IDPreviousStatus, N' ', IDNewStatus, N' ', IDUser, N' ', Source, N' [', Comment, N']') FROM dbo.PaymentStatusHistory WHERE IDPayment = {order.Payment}
            UNION ALL SELECT CONCAT(N'order history ', IDPreviousStatus, N' ', IDNewStatus, N' ', IDUser, N' [', Comment, N']') FROM dbo.OrderStatusHistory WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'reservation ', Status, N' hours ', DATEDIFF(HOUR, SYSUTCDATETIME(), DATEADD(MINUTE, 30, ExpiresAt))) FROM dbo.Reservations WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'movement ', IDVariant, N' ', IDInventoryMovementType, N' ', Quantity, N' ', IDUser, N' ', LEFT(Reason, CHARINDEX(N' order ', Reason) + 6))
                      FROM dbo.InventoryMovements WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'money ', Type, N' ', Amount, N' ', IDUser) FROM dbo.FinancialMovements WHERE IDOrder = {order.Id}
            UNION ALL SELECT CONCAT(N'refund ', Amount, N' ', Status, N' [', Reason, N']') FROM dbo.Refunds WHERE IDPayment = {order.Payment}
            UNION ALL SELECT CONCAT(N'audit ', Module, N' ', Action, N' ', PreviousValue, N' ', NewValue, N' ', IDUser) FROM dbo.AuditLog
                      WHERE (Module = N'Payments' AND EntityName = N'Payment' AND EntityKey = N'{order.Payment}') OR (Module = N'Orders' AND EntityName = N'Order' AND EntityKey = N'{order.Id}')
            """);
        return string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));
    }

    private async Task<int> NumberAsync(string query) => Convert.ToInt32((await database.QueryAsync($"SELECT Value = ({query})"))[0]["Value"], CultureInfo.InvariantCulture);
}
