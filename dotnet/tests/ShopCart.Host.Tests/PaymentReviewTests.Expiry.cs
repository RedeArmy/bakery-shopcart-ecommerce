using System.Globalization;
using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Cart.Infrastructure;
using ShopCart.Payments.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El vencimiento (antes <c>SP_Jobs_ExpirePayments</c>), sobre los mismos pedidos gemelos.</summary>
public sealed partial class PaymentReviewTests
{
    // cspell:disable
    [Theory]
    [InlineData(Cash, false, false, 6)]
    // El depósito rechazado sin un nuevo intento: manda el plazo de la reserva
    [InlineData(Deposit, true, false, 6)]
    // Con el comprobante en revisión no vence nada
    [InlineData(Deposit, false, false, 1)]
    [InlineData(Cash, false, true, 1)]
    public async Task Expiring_leaves_what_the_procedure_leaves(string kind, bool rejected, bool notDueYet, int orderStatus)
    {
        var subject = await DueOrderAsync(kind, rejected, notDueYet);
        using var host = new DatabaseApiFactory(database.ConnectionString);
        await host.Services.GetRequiredService<UnpaidOrderExpiry>().RunAsync(TestContext.Current.CancellationToken);
        var twin = await DueOrderAsync(kind, rejected, notDueYet);
        await database.ExecuteAsync("EXEC dbo.SP_Payments_ExpirePending;");

        (await SnapshotAsync((subject.Id, subject.Payment))).ShouldBe(await SnapshotAsync((twin.Id, twin.Payment)));
        (await NumberAsync($"SELECT IDOrderStatus FROM dbo.Orders WHERE IDOrder = {subject.Id}")).ShouldBe(orderStatus);
        var open = orderStatus == 6 ? 0 : 1;
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.CouponUsages WHERE IDOrder = {subject.Id} AND IsVoided = 0")).ShouldBe(open);
        (await NumberAsync($"SELECT UsageCount FROM dbo.Coupons WHERE Code = N'REV{subject.Id}'")).ShouldBe(open);
    }

    [Fact]
    public async Task Only_the_abandoned_reservations_without_an_order_are_released()
    {
        var expired = await CartReservationAsync(minutes: -1);
        var alive = await CartReservationAsync(minutes: 10);
        var ordered = await DueOrderAsync(Cash, rejected: false, notDueYet: false);
        var before = (await StockAsync()).Reserved;
        using var host = new DatabaseApiFactory(database.ConnectionString);
        var job = host.Services.GetRequiredService<AbandonedReservationExpiry>();

        await job.RunAsync(TestContext.Current.CancellationToken);
        await job.RunAsync(TestContext.Current.CancellationToken);

        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDReservation = {expired} AND Status = N'Expired'")).ShouldBe(1);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDReservation = {alive} AND Status = N'Active'")).ShouldBe(1);
        (await StockAsync()).Reserved.ShouldBe(before - 10);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDOrder = {ordered.Id} AND Status = N'Active'")).ShouldBe(1);
    }

    [Fact]
    public async Task A_backlog_larger_than_a_batch_is_released_in_one_run()
    {
        // 450 reservas: tres lotes de 200
        await database.ExecuteAsync($"""
            DECLARE @n INT = 0;
            WHILE @n < 450
            BEGIN
              INSERT dbo.Carts (IDUser, Status) VALUES ({_customer}, N'Converted');
              INSERT dbo.Reservations (IDCart, IDUser, Status, ExpiresAt) VALUES (SCOPE_IDENTITY(), {_customer}, N'Active', DATEADD(MINUTE, -1, SYSUTCDATETIME()));
              INSERT dbo.ReservationLines (IDReservation, IDVariant, Quantity) VALUES (SCOPE_IDENTITY(), {_unit}, 1);
              UPDATE dbo.Variants SET OnHandStock = OnHandStock + 1, ReservedStock = ReservedStock + 1 WHERE IDVariant = {_unit};
              SET @n += 1;
            END
            """);
        var before = (await StockAsync()).Reserved;
        using var host = new DatabaseApiFactory(database.ConnectionString);

        await host.Services.GetRequiredService<AbandonedReservationExpiry>().RunAsync(TestContext.Current.CancellationToken);

        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDUser = {_customer} AND IDOrder IS NULL AND Status = N'Active' AND ExpiresAt <= SYSUTCDATETIME()"))
            .ShouldBe(0);
        (await StockAsync()).Reserved.ShouldBe(before - 450);
    }

    [Fact]
    public async Task A_run_is_skipped_while_another_instance_holds_the_lock()
    {
        var order = await DueOrderAsync(Cash, rejected: false, notDueYet: false);
        using var host = new DatabaseApiFactory(database.ConnectionString);
        var job = host.Services.GetRequiredService<UnpaidOrderExpiry>();

        // El bloqueo se suelta a mano: al cerrar la conexión, el servidor puede tardar en terminar la sesión
        await using (var other = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString))
        {
            await other.OpenAsync(TestContext.Current.CancellationToken);
            await using var take = new SqlCommand(
                "EXEC sys.sp_getapplock @Resource = N'Job:ExpirePayments', @LockMode = N'Exclusive', @LockOwner = N'Session';", other);
            await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            await job.RunAsync(TestContext.Current.CancellationToken);
            (await NumberAsync($"SELECT IDOrderStatus FROM dbo.Orders WHERE IDOrder = {order.Id}")).ShouldBe(1);
            await using var release = new SqlCommand("EXEC sys.sp_releaseapplock @Resource = N'Job:ExpirePayments', @LockOwner = N'Session';", other);
            await release.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await job.RunAsync(TestContext.Current.CancellationToken);
        (await NumberAsync($"SELECT IDOrderStatus FROM dbo.Orders WHERE IDOrder = {order.Id}")).ShouldBe(6);
    }

    // Varias ejecuciones a la vez y un cobro en efectivo del mismo pedido: se paga o se cancela, nunca las dos cosas
    [Fact]
    public async Task Runs_at_once_and_a_confirmation_leave_each_order_resolved_once()
    {
        var orders = new List<(int Id, int Payment)>();
        for (var index = 0; index < 4; index++)
        {
            orders.Add(await DueOrderAsync(Cash, rejected: false, notDueYet: false));
        }

        using var host = new DatabaseApiFactory(database.ConnectionString);
        var job = host.Services.GetRequiredService<UnpaidOrderExpiry>();

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => job.RunAsync(TestContext.Current.CancellationToken))
            .Append(ReviewAsync(orders[^1].Payment, "confirm-cash")));
        await job.RunAsync(TestContext.Current.CancellationToken);

        foreach (var order in orders)
        {
            var status = await NumberAsync($"SELECT IDOrderStatus FROM dbo.Orders WHERE IDOrder = {order.Id}");
            var charges = await NumberAsync($"SELECT COUNT(*) FROM dbo.FinancialMovements WHERE IDOrder = {order.Id} AND Type = N'Charge'");
            (status, charges).ShouldBeOneOf((6, 0), (2, 1));
            (await NumberAsync($"SELECT COUNT(*) FROM dbo.OrderStatusHistory WHERE IDOrder = {order.Id} AND IDNewStatus IN (2, 6)")).ShouldBe(1);
            (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDOrder = {order.Id} AND Status = N'Active'")).ShouldBe(0);
        }
    }

    // Las demás pruebas entran como sa: aquí los trabajos y la cancelación corren con una cuenta que solo tiene los dos roles
    [Fact]
    public async Task The_application_account_can_expire_and_cancel()
    {
        var order = await DueOrderAsync(Cash, rejected: false, notDueYet: false);
        var other = await DueOrderAsync(Cash, rejected: false, notDueYet: true);
        var reservation = await CartReservationAsync(minutes: -1);
        using var host = new DatabaseApiFactory(await ApplicationLoginAsync());

        await host.Services.GetRequiredService<UnpaidOrderExpiry>().RunAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<AbandonedReservationExpiry>().RunAsync(TestContext.Current.CancellationToken);
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orders/{other.Id}/cancel");
        request.Headers.Authorization = new("Bearer", TestTokens.Sign("Customer", _customer.ToString(CultureInfo.InvariantCulture)));
        request.Headers.Add("Idempotency-Key", $"prueba-cancelar-{Guid.NewGuid():N}");
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Orders WHERE IDOrder IN ({order.Id}, {other.Id}) AND IDOrderStatus = 6")).ShouldBe(2);
        (await NumberAsync($"SELECT COUNT(*) FROM dbo.Reservations WHERE IDReservation = {reservation} AND Status = N'Expired'")).ShouldBe(1);
    }

    private async Task<(int Id, int Payment)> DueOrderAsync(string kind, bool rejected, bool notDueYet)
    {
        var order = await OrderAsync(kind, "170.00");
        var expiry = notDueYet ? "DATEADD(HOUR, 1, SYSUTCDATETIME())" : "DATEADD(MINUTE, -1, SYSUTCDATETIME())";
        await database.ExecuteAsync($"""
            UPDATE dbo.Payments SET ExpiresAt = {expiry}{(rejected ? ", IDPaymentStatus = 4" : string.Empty)} WHERE IDPayment = {order.Payment};
            UPDATE dbo.Reservations SET ExpiresAt = {expiry} WHERE IDOrder = {order.Id};
            INSERT dbo.Coupons (Code, Type, Value, StartsAt, EndsAt, UsageCount) VALUES (N'REV{order.Id}', N'FixedAmount', 1, '2026-01-01', '2031-01-01', 1);
            DECLARE @coupon INT = SCOPE_IDENTITY();
            UPDATE dbo.Orders SET IDCoupon = @coupon WHERE IDOrder = {order.Id};
            INSERT dbo.CouponUsages (IDCoupon, IDOrder, IDUser, DiscountAmount) VALUES (@coupon, {order.Id}, {_customer}, 1);
            """);
        return order;
    }

    // Cuatro unidades sueltas y un paquete de seis apartados por un carrito sin pedido
    private async Task<int> CartReservationAsync(int minutes)
    {
        await database.ExecuteAsync($"""
            INSERT dbo.Carts (IDUser, Status) VALUES ({_customer}, N'Converted');
            INSERT dbo.Reservations (IDCart, IDUser, Status, ExpiresAt) VALUES (SCOPE_IDENTITY(), {_customer}, N'Active', DATEADD(MINUTE, {minutes}, SYSUTCDATETIME()));
            DECLARE @reservation INT = SCOPE_IDENTITY();
            INSERT dbo.ReservationLines (IDReservation, IDVariant, Quantity) VALUES (@reservation, {_unit}, 4), (@reservation, {_pack}, 1);
            UPDATE dbo.Variants SET ReservedStock = ReservedStock + 10 WHERE IDVariant = {_unit};
            """);
        return await NumberAsync($"SELECT MAX(IDReservation) FROM dbo.Reservations WHERE IDUser = {_customer} AND IDOrder IS NULL");
    }

    private async Task<string> ApplicationLoginAsync()
    {
        var password = $"{Guid.NewGuid():N}aA1!";
        await database.ExecuteAsync($"""
            IF SUSER_ID(N'shopcart_jobs_test') IS NULL CREATE LOGIN shopcart_jobs_test WITH PASSWORD = N'{password}';
            ELSE ALTER LOGIN shopcart_jobs_test WITH PASSWORD = N'{password}';
            IF USER_ID(N'shopcart_jobs_test') IS NULL CREATE USER shopcart_jobs_test FOR LOGIN shopcart_jobs_test;
            ALTER ROLE shopcart_reader ADD MEMBER shopcart_jobs_test;
            ALTER ROLE shopcart_writer ADD MEMBER shopcart_jobs_test;
            """);
        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = "shopcart_jobs_test", Password = password }.ConnectionString;
    }
}
