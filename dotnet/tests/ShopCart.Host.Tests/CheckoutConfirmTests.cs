// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using ShopCart.Cart.Domain;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las formas de pago y la creación del pedido. Lo que escribe .NET se compara con lo que escribía SP_Orders_CreateOrder, y las fechas
/// con las funciones de SQL: el proyecto de pruebas conserva ambos en <c>ReferenceProcedures</c>.
/// </summary>
[Trait("Category", "Database")]
public sealed class CheckoutConfirmTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string ConfirmPath = "/api/v1/checkout/confirm";
    private const string MethodsPath = "/api/v1/checkout/payment-methods";

    private const string Cleanup = """
        DECLARE @users TABLE (IDUser INT PRIMARY KEY);
        INSERT @users SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@cobro.test' OR FullName = N'Invitado del cobro';
        DECLARE @orders TABLE (IDOrder INT PRIMARY KEY);
        INSERT @orders SELECT IDOrder FROM dbo.Orders WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.PaymentDeposits WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        DISABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        DISABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DELETE FROM dbo.OrderStatusHistory WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.PaymentStatusHistory WHERE IDPayment IN (SELECT IDPayment FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders));
        ENABLE TRIGGER dbo.TR_PaymentStatusHistory_Immutable ON dbo.PaymentStatusHistory;
        ENABLE TRIGGER dbo.TR_OrderStatusHistory_Immutable ON dbo.OrderStatusHistory;
        DELETE FROM dbo.Payments WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.CouponUsages WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.ReservationLines WHERE IDReservation IN (SELECT IDReservation FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM @users));
        DELETE FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.OrderLines WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.Orders WHERE IDOrder IN (SELECT IDOrder FROM @orders);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM @users));
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.Addresses WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.Coupons WHERE Code LIKE N'PRUEBACOBRO%';
        DELETE FROM dbo.Branches WHERE Name LIKE N'Prueba cobro%';
        DELETE FROM dbo.BankAccounts WHERE BankName LIKE N'Prueba cobro%';
        DELETE FROM dbo.PaymentMethods WHERE Code LIKE N'PRUEBACOBRO%';
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBACOB%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba cobro%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba cobro%';
        DELETE FROM dbo.Users WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-cob-%';
        """;

    private int _category;
    private int _branch;
    private int _bank;
    private int _deposit;
    private int _cash;
    private int _card;
    private int _users;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        _category = await IdAsync("INSERT dbo.Categories (Name) VALUES (N'Prueba cobro'); SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;");
        _branch = await IdAsync("""
            INSERT dbo.Branches (Name, Line1, Municipality, Department, Phone, OpeningHours)
            VALUES (N'Prueba cobro centro', N'6a avenida 1-10', N'Guatemala', N'Guatemala', N'22220000', N'8 a 18');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        _bank = await IdAsync("""
            INSERT dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName) VALUES (N'Prueba cobro banco', N'Checking', N'000-1', N'Lucas');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        _card = await MethodAsync("Card", delivery: true);
        _deposit = await MethodAsync("Deposit", delivery: true);
        _cash = await MethodAsync("Cash", delivery: false);
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    [Theory]
    [InlineData("Delivery", "Deposit", 0, null)]
    [InlineData("Delivery", "Deposit", 3, "Percentage")]
    [InlineData("Pickup", "Cash", 1, "FixedAmount")]
    [InlineData("Pickup", "Deposit", 0, null)]
    public async Task Creates_the_order_like_the_procedure(string fulfilment, string kind, int leadDays, string? couponType)
    {
        var first = await VariantAsync(50, "145.00", leadDays);
        var second = await VariantAsync(50, "55.45");
        var value = couponType == "Percentage" ? "12.50" : "10.00";
        var coupon = couponType is null ? (int?)null : await CouponAsync(couponType, value);
        var method = kind == "Cash" ? _cash : _deposit;
        var reference = await CustomerAsync(coupon, (first, 2), (second, 3));
        var bank = kind == "Deposit" ? Number(_bank) : "NULL";
        var (address, branch) = fulfilment == "Delivery" ? (Number(reference.Address), "NULL") : ("NULL", Number(_branch));
        await database.ExecuteAsync($"""
            DECLARE @reservation INT;
            EXEC dbo.SP_Inventory_ReserveStock @IDUser = {reference.User}, @IDCart = {reference.Cart}, @IDReservation = @reservation OUTPUT;
            EXEC dbo.SP_Orders_CreateOrder @IDUser = {reference.User}, @IDReservation = @reservation, @IDAddress = {address}, @IDBranch = {branch},
                 @FulfilmentType = N'{fulfilment}', @IDPaymentMethod = {method}, @IDBankAccount = {bank}, @IdempotencyKey = N'prueba-cob-ref-{reference.User}';
            """);
        var customer = await CustomerAsync(coupon, (first, 2), (second, 3));
        var reservation = await StartAsync(customer.User);

        var reply = await ConfirmAsync(customer.User, Body(reservation, fulfilment, method, customer.Address, bank: kind == "Deposit" ? _bank : null));

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", ConfirmPath, 201, reply.Body).ShouldBeEmpty();
        (await SnapshotAsync(customer.User)).ShouldBe(await SnapshotAsync(reference.User));
        var order = reply.Body!["idOrder"]!.GetValue<int>();
        reply.Body["orderNumber"]!.GetValue<string>().ShouldMatch($"^PED-[0-9]{{4}}-{order:D6}$");
        // Los dos plazos salen del mismo instante, con los segundos que separan una llamada de la otra
        (await IdAsync($"""
            SELECT ABS(DATEDIFF(SECOND, MIN(p.ExpiresAt), MAX(p.ExpiresAt))) AS Id FROM dbo.Payments AS p
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder WHERE o.IDUser IN ({reference.User}, {customer.User})
            """)).ShouldBeLessThan(120);
    }

    [Fact]
    public async Task Repeating_the_request_gives_the_same_order()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10), 1));
        var body = Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address, notes: "  Tocar el timbre  ");
        var key = Key();

        var created = await ConfirmAsync(customer.User, body, key);
        var replayed = await ConfirmAsync(customer.User, body, key);
        // Sin la respuesta guardada, el pedido ya creado se reconoce por la llave que quedó en el pago
        await database.ExecuteAsync($"DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey = N'{key}'");
        var recognised = await ConfirmAsync(customer.User, body, key);
        var another = await ConfirmAsync(customer.User, body);

        created.Status.ShouldBe(HttpStatusCode.Created);
        replayed.Replayed.ShouldBeTrue();
        replayed.Body!.ToJsonString().ShouldBe(created.Body!.ToJsonString());
        recognised.Body!.ToJsonString().ShouldBe(created.Body.ToJsonString());
        // Un pedido, un solo aviso, aunque la petición se repita (TD-41)
        var order = created.Body["idOrder"]!.GetValue<int>();
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Outbox WHERE Kind = N'OrderPlaced' AND Reference = {order}")).ShouldBe(1);
        await database.AssertNoticeIsDeliveredAsync(order, $"Recibimos su pedido {created.Body["orderNumber"]!.GetValue<string>()}");
        Refused(another, HttpStatusCode.Conflict, "CONFLICT", "The reservation already belongs to another order.");
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User} AND DeliveryNotes = N'Tocar el timbre'")).ShouldBe(1);
    }

    [Theory]
    [InlineData("UPDATE dbo.Reservations SET CreatedAt = '2020-01-01', ExpiresAt = '2020-01-02' WHERE IDUser = {0}", 409, "RESERVATION_EXPIRED", "The reservation is no longer valid.")]
    [InlineData("UPDATE ci SET Quantity = 2 FROM dbo.CartItems AS ci JOIN dbo.Carts AS c ON c.IDCart = ci.IDCart WHERE c.IDUser = {0}", 409, "RESERVATION_EXPIRED", "The cart changed after the reservation.")]
    [InlineData("UPDATE v SET IsActive = 0 FROM dbo.Variants AS v JOIN dbo.CartItems AS ci ON ci.IDVariant = v.IDVariant JOIN dbo.Carts AS c ON c.IDCart = ci.IDCart WHERE c.IDUser = {0}", 409, "INSUFFICIENT_STOCK", "One or more units are no longer available.")]
    [InlineData("UPDATE dbo.Addresses SET IsActive = 0 WHERE IDUser = {0}", 404, "NOT_FOUND", "Address not found.")]
    [InlineData("UPDATE dbo.Users SET IsGuest = 1, Email = N'guest-{0}@guest.invalid', FullName = N'Invitado del cobro' WHERE IDUser = {0}", 422, "GUEST_CONTACT_REQUIRED", "A guest must give a contact email before ordering.")]
    public async Task Refuses_what_changed_after_the_reservation(string change, int status, string code, string message)
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10), 1));
        var reservation = await StartAsync(customer.User);
        await database.ExecuteAsync(string.Format(CultureInfo.InvariantCulture, change, customer.User));

        var reply = await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address));

        Refused(reply, (HttpStatusCode)status, code, message);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(0);
    }

    // Las líneas y el encabezado salen del mismo cálculo, así que solo un defecto los separa: se imita guardando las líneas sin céntimos.
    // Cada clase tiene su copia del esquema, y la columna vuelve a como estaba
    [Fact]
    public async Task Lines_that_do_not_add_up_to_the_header_create_nothing()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10, "10.40"), 1));
        var reservation = await StartAsync(customer.User);
        await database.ExecuteAsync("""
            ALTER TABLE dbo.OrderLines DROP CONSTRAINT CK_OrderLines_LineTotal;
            ALTER TABLE dbo.OrderLines ALTER COLUMN LineTotal DECIMAL(18, 0) NOT NULL;
            """);
        try
        {
            var reply = await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address));

            Refused(reply, HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The order lines do not add up to the order total.");
            (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(0);
        }
        finally
        {
            await database.ExecuteAsync("""
                ALTER TABLE dbo.OrderLines ALTER COLUMN LineTotal DECIMAL(18, 2) NOT NULL;
                ALTER TABLE dbo.OrderLines WITH NOCHECK ADD CONSTRAINT CK_OrderLines_LineTotal CHECK (LineTotal = Quantity * UnitPrice - LineDiscount);
                """);
        }
    }

    [Fact]
    public async Task Refuses_a_request_that_does_not_fit_and_creates_nothing()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10, leadDays: 2), 1));
        var stranger = await CustomerAsync(null);
        var reservation = await StartAsync(customer.User);
        var today = DeliveryWindow.LocalDay(DateTime.UtcNow);

        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _card, customer.Address)),
            HttpStatusCode.UnprocessableEntity, "PAYMENT_METHOD_UNAVAILABLE", "The payment method is not offered for this order");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _cash, customer.Address)),
            HttpStatusCode.UnprocessableEntity, "PAYMENT_METHOD_UNAVAILABLE", "The payment method is not offered for this order");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, null)),
            HttpStatusCode.BadRequest, "VALIDATION_ERROR", "A delivery needs an address and no branch");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Pickup", _deposit, null, notes: "Timbre")),
            HttpStatusCode.BadRequest, "VALIDATION_ERROR", "Delivery notes apply to a delivery only");
        Refused(await ConfirmAsync(stranger.User, Body(reservation, "Delivery", _deposit, stranger.Address)),
            HttpStatusCode.NotFound, "NOT_FOUND", "Reservation not found.");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, stranger.Address)),
            HttpStatusCode.NotFound, "NOT_FOUND", "Address not found.");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address, date: today.AddDays(1))),
            HttpStatusCode.UnprocessableEntity, "DELIVERY_DATE_TOO_SOON", "The requested delivery date is earlier than the lead time of the products allows.");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address, date: today.AddDays(2))),
            HttpStatusCode.UnprocessableEntity, "DEPOSIT_UNAVAILABLE_FOR_DATE", "Too little time remains before the delivery date to pay by deposit.");
        Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address, bank: int.MaxValue)),
            HttpStatusCode.NotFound, "NOT_FOUND", "Bank account not found.");
        var malformed = await ConfirmAsync(customer.User, """{"idReservation":0,"fulfilmentType":"Mail","deliveryDate":"soon"}""");
        malformed.Status.ShouldBe(HttpStatusCode.BadRequest);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser IN ({customer.User}, {stranger.User})")).ShouldBe(0);
    }

    [Fact]
    public async Task A_coupon_that_stopped_applying_is_refused_with_its_code()
    {
        var coupon = await CouponAsync("FixedAmount", "10.00");
        var customer = await CustomerAsync(coupon, (await VariantAsync(10), 1));
        var reservation = await StartAsync(customer.User);
        await database.ExecuteAsync($"UPDATE dbo.Coupons SET StartsAt = '2020-01-01', EndsAt = '2020-01-02' WHERE IDCoupon = {coupon}");

        var reply = await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address));

        Refused(reply, HttpStatusCode.UnprocessableEntity, "COUPON_EXPIRED", "The coupon has expired.");
        (await IdAsync($"SELECT UsageCount AS Id FROM dbo.Coupons WHERE IDCoupon = {coupon}")).ShouldBe(0);
    }

    [Theory]
    [InlineData("comprador", 1, null, 409)]
    [InlineData("alias+", null, 1, 422)]
    public async Task The_last_use_of_a_coupon_goes_to_one_order(string mailbox, int? total, int? perCustomer, int status)
    {
        var coupon = await CouponAsync("FixedAmount", "10.00", total, perCustomer);
        var variant = await VariantAsync(100, "45.00");
        var bodies = new List<(int User, string Body)>();
        for (var i = 0; i < 6; i++)
        {
            // Los alias comparten la clave del correo: son la misma persona para el límite por cliente
            var customer = await CustomerAsync(coupon, $"{mailbox}{i}@cobro.test", (variant, 1));
            bodies.Add((customer.User, Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address)));
        }

        var replies = await Task.WhenAll(bodies.Select(item => ConfirmAsync(item.User, item.Body)));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Count(reply => reply.Status == (HttpStatusCode)status).ShouldBe(5);
        (await IdAsync($"SELECT UsageCount AS Id FROM dbo.Coupons WHERE IDCoupon = {coupon}")).ShouldBe(1);
    }

    [Fact]
    public async Task A_closed_branch_or_a_retired_method_creates_nothing()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10), 1));
        var reservation = await StartAsync(customer.User);
        var body = Body(reservation, "Pickup", _deposit, null);

        await database.ExecuteAsync($"UPDATE dbo.Branches SET IsActive = 0 WHERE IDBranch = {_branch}");
        Refused(await ConfirmAsync(customer.User, body), HttpStatusCode.NotFound, "NOT_FOUND", "Branch not found.");
        await database.ExecuteAsync($"UPDATE dbo.PaymentMethods SET IsActive = 0 WHERE IDPaymentMethod = {_deposit}");
        Refused(await ConfirmAsync(customer.User, body),
            HttpStatusCode.UnprocessableEntity, "PAYMENT_METHOD_UNAVAILABLE", "The payment method is not offered for this order");
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(0);
    }

    [Fact]
    public async Task Without_an_active_bank_account_the_deposit_is_neither_offered_nor_accepted()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10), 1));
        var reservation = await StartAsync(customer.User);
        var active = (await database.QueryAsync("SELECT IDBankAccount FROM dbo.BankAccounts WHERE IsActive = 1"))
            .Select(row => Number((int)row["IDBankAccount"]!)).ToList();
        await database.ExecuteAsync("UPDATE dbo.BankAccounts SET IsActive = 0");

        try
        {
            var offer = await ApiClient.GetAsync(database, $"{MethodsPath}?fulfilment=Delivery", TestTokens.Sign("Customer", Number(customer.User)));
            var deposit = offer.Body!["methods"]!.AsArray().Single(method => method!["idPaymentMethod"]!.GetValue<int>() == _deposit)!;
            deposit["available"]!.GetValue<bool>().ShouldBeFalse();
            deposit["reason"]!.GetValue<string>().ShouldBe("DEPOSIT_UNAVAILABLE_NO_ACCOUNT");

            Refused(await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address)),
                HttpStatusCode.UnprocessableEntity, "DEPOSIT_UNAVAILABLE_NO_ACCOUNT", "There is no bank account to deposit into.");
            (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(0);
        }
        finally
        {
            await database.ExecuteAsync($"UPDATE dbo.BankAccounts SET IsActive = 1 WHERE IDBankAccount IN ({string.Join(',', active)})");
        }
    }

    [Fact]
    public async Task A_coupon_that_covers_the_whole_cart_is_not_an_order()
    {
        var coupon = await CouponAsync("FixedAmount", "10.00");
        var customer = await CustomerAsync(coupon, (await VariantAsync(10), 1));
        var reservation = await StartAsync(customer.User);

        var reply = await ConfirmAsync(customer.User, Body(reservation, "Delivery", _deposit, customer.Address));

        reply.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(0);
        (await IdAsync($"SELECT UsageCount AS Id FROM dbo.Coupons WHERE IDCoupon = {coupon}")).ShouldBe(0);
    }

    [Fact]
    public async Task A_guest_with_a_contact_email_orders_but_never_with_a_coupon()
    {
        var variant = await VariantAsync(10, "45.00");
        var coupon = await CouponAsync("FixedAmount", "10.00");
        var guest = await CustomerAsync(null, (variant, 1));
        var withCoupon = await CustomerAsync(null, (variant, 1));
        var reservation = await StartAsync(guest.User);
        var other = await StartAsync(withCoupon.User);
        await database.ExecuteAsync($"""
            UPDATE dbo.Users SET IsGuest = 1, PasswordHash = N'!', FullName = N'Invitado del cobro' WHERE IDUser IN ({guest.User}, {withCoupon.User});
            -- Un cupón que llegara al carrito por otro camino, no por la aplicación de cupones
            UPDATE dbo.Carts SET IDCoupon = {coupon} WHERE IDCart = {withCoupon.Cart};
            """);

        var created = await ConfirmAsync(guest.User, Body(reservation, "Delivery", _deposit, guest.Address));
        var refused = await ConfirmAsync(withCoupon.User, Body(other, "Delivery", _deposit, withCoupon.Address));

        created.Status.ShouldBe(HttpStatusCode.Created);
        refused.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("ACCOUNT_REQUIRED");
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {withCoupon.User}")).ShouldBe(0);
    }

    [Fact]
    public async Task A_key_already_used_for_another_order_is_a_conflict()
    {
        var variant = await VariantAsync(10);
        var customer = await CustomerAsync(null, (variant, 1));
        var key = Key();
        var first = await ConfirmAsync(customer.User, Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address), key);
        await database.ExecuteAsync($"""
            DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey = N'{key}';
            INSERT dbo.Carts (IDUser, Status) VALUES ({customer.User}, N'Active');
            INSERT dbo.CartItems (IDCart, IDVariant, Quantity) VALUES (SCOPE_IDENTITY(), {variant}, 1);
            """);

        var second = await ConfirmAsync(customer.User, Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address), key);

        first.Status.ShouldBe(HttpStatusCode.Created);
        Refused(second, HttpStatusCode.Conflict, "IDEMPOTENCY_KEY_IN_USE", "The key was already used for another order.");
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(1);
    }

    [Fact]
    public async Task Ten_simultaneous_confirmations_create_one_order()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(100), 5));
        var body = Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address);

        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ConfirmAsync(customer.User, body)));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Count(reply => reply.Status == HttpStatusCode.Conflict).ShouldBe(9);
    }

    [Fact]
    public async Task Ten_simultaneous_requests_with_one_key_run_it_once()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(100), 5));
        var body = Body(await StartAsync(customer.User), "Delivery", _deposit, customer.Address);
        var key = $"prueba-cob-carrera-{customer.User}";

        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ConfirmAsync(customer.User, body, key)));

        // La llave deja pasar a una sola: las demás esperan (409) o reciben la respuesta ya guardada
        replies.Count(reply => reply.Status == HttpStatusCode.Created && !reply.Replayed).ShouldBe(1);
        replies.Where(reply => reply.Status != HttpStatusCode.Created)
            .ShouldAllBe(reply => reply.Status == HttpStatusCode.Conflict && reply.Body!["error"]!["code"]!.GetValue<string>() == "REQUEST_IN_PROGRESS");
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {customer.User}")).ShouldBe(1);
    }

    [Theory]
    [InlineData("Delivery", 0)]
    [InlineData("Delivery", 3)]
    [InlineData("Pickup", 0)]
    public async Task Offers_the_methods_and_dates_of_the_procedure(string fulfilment, int leadDays)
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10, leadDays: leadDays), 1));

        var reply = await ApiClient.GetAsync(database, $"{MethodsPath}?fulfilment={fulfilment}", TestTokens.Sign("Customer", Number(customer.User)));

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("GET", MethodsPath, 200, reply.Body).ShouldBeEmpty();
        var expected = (await database.QueryAsync($"EXEC dbo.SP_Payments_GetMethodsAndWindow @IDUser = {customer.User}"))[0];
        var body = reply.Body!;
        body["deliveryDate"]!.GetValue<string>().ShouldBe(Day(expected["DeliveryDate"]));
        body["estimatedDeliveryDate"]!.GetValue<string>().ShouldBe(Day(expected["EstimatedDeliveryDate"]));
        body["earliestDeliveryDate"]!.GetValue<string>().ShouldBe(Day(expected["EarliestDeliveryDate"]));
        body["deliveryDateAllowed"]!.GetValue<bool>().ShouldBe((bool)expected["DeliveryDateAllowed"]!);
        var offered = body["methods"]!.AsArray().Select(method => method!["idPaymentMethod"]!.GetValue<int>()).ToList();
        offered.ShouldContain(_deposit);
        offered.ShouldNotContain(_card);
        offered.Contains(_cash).ShouldBe(fulfilment == "Pickup");
        Method(body, _deposit)["available"]!.GetValue<bool>().ShouldBe((bool)expected["DepositAvailable"]!);
        body["bankAccounts"]!.AsArray().Select(account => account!["idBankAccount"]!.GetValue<int>()).ShouldContain(_bank);
    }

    [Fact]
    public async Task A_date_too_close_closes_the_deposit_and_hides_the_accounts()
    {
        var customer = await CustomerAsync(null, (await VariantAsync(10, leadDays: 3), 1));
        var today = DeliveryWindow.LocalDay(DateTime.UtcNow);

        var reply = await ApiClient.GetAsync(
            database, $"{MethodsPath}?deliveryDate={today:yyyy-MM-dd}", TestTokens.Sign("Customer", Number(customer.User)));

        reply.Body!["deliveryDateAllowed"]!.GetValue<bool>().ShouldBeFalse();
        Method(reply.Body, _deposit)["reason"]!.GetValue<string>().ShouldBe("DELIVERY_DATE_TOO_SOON");
        Method(reply.Body, _deposit)["deadlineAt"].ShouldBeNull();
        reply.Body["bankAccounts"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Dates_match_the_database_functions()
    {
        var settings = (await database.QueryAsync("""
            SELECT Hours = ISNULL((SELECT TRY_CAST(SettingValue AS INT) FROM dbo.Configuration WHERE SettingKey = N'DepositReservationHours'), 24),
                   Minimum = ISNULL((SELECT TRY_CAST(SettingValue AS INT) FROM dbo.Configuration WHERE SettingKey = N'MinDepositHours'), 2)
            """))[0];
        var configured = new CheckoutSettings(MinDepositHours: (int)settings["Minimum"]!, DepositReservationHours: (int)settings["Hours"]!);
        var random = new Random(20261224);
        var start = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < 300; i++)
        {
            // Instantes a cualquier hora, con milisegundos, y anticipaciones de cero a diez días
            var now = start.AddMilliseconds(random.NextInt64(0, 40L * 24 * 3600 * 1000));
            var lead = random.Next(0, 11);
            var delivery = DeliveryWindow.LocalDay(now).AddDays(random.Next(0, 13));
            var at = now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
            var row = (await database.QueryAsync($"""
                SELECT w.DeadlineAt, w.MinutesAvailable, e.EstimatedDate
                FROM dbo.FU_Payments_DepositWindow('{delivery:yyyy-MM-dd}', {lead}, '{at}') AS w
                OUTER APPLY dbo.FU_Checkout_EstimatedDeliveryDate({lead}, '{at}') AS e
                """))[0];

            var deadline = DeliveryWindow.DepositFor(delivery, lead, now, configured);

            deadline.At.ShouldBe((DateTime)row["DeadlineAt"]!, at);
            deadline.Minutes.ShouldBe((int)row["MinutesAvailable"]!, at);
            var estimated = DeliveryWindow.EstimatedDate(lead, now, configured, ProductionCalendar.Open);
            Day(estimated.ToDateTime(TimeOnly.MinValue)).ShouldBe(
                row["EstimatedDate"] is { } day ? Day(day) : Day(DeliveryWindow.LocalDay(now).AddDays(lead).ToDateTime(TimeOnly.MinValue)), at);
        }
    }

    [Fact]
    public async Task An_order_is_taken_up_to_the_last_date_and_not_after_it()
    {
        var variant = await VariantAsync(10);
        var last = DeliveryWindow.LocalDay(DateTime.UtcNow).AddDays(60);
        var late = await CustomerAsync(null, (variant, 1));
        var onTime = await CustomerAsync(null, (variant, 1));

        Refused(await ConfirmAsync(late.User, Body(await StartAsync(late.User), "Pickup", _cash, null, date: last.AddDays(1))),
            HttpStatusCode.UnprocessableEntity, "DELIVERY_DATE_TOO_FAR", "The requested delivery date is further ahead than orders are taken.");
        var accepted = await ConfirmAsync(onTime.User, Body(await StartAsync(onTime.User), "Pickup", _deposit, null, date: last));

        accepted.Status.ShouldBe(HttpStatusCode.Created);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {late.User}")).ShouldBe(0);
        var offer = await ApiClient.GetAsync(
            database, $"{MethodsPath}?fulfilment=Pickup&deliveryDate={last.AddDays(1):yyyy-MM-dd}", TestTokens.Sign("Customer", Number(late.User)));
        offer.Body!["deliveryDateAllowed"]!.GetValue<bool>().ShouldBeFalse();
        offer.Body["methods"]!.AsArray().ShouldAllBe(method => method!["reason"]!.GetValue<string>() == "DELIVERY_DATE_TOO_FAR");
    }

    [Fact]
    public async Task The_estimate_skips_closed_days_and_an_order_for_one_is_refused()
    {
        var variant = await VariantAsync(10);
        var first = await CustomerAsync(null, (variant, 1));
        var second = await CustomerAsync(null, (variant, 1));
        var estimated = await EstimateAsync(first.User);
        var after = DateOnly.Parse(estimated, CultureInfo.InvariantCulture).AddDays(1);
        var weekday = 1 << (ProductionCalendar.IsoDay(after) - 1);
        await database.ExecuteAsync($"""
            INSERT dbo.ClosedDates (ClosedDate) VALUES ('{estimated}');
            UPDATE dbo.Configuration SET SettingValue = N'{weekday}' WHERE SettingKey = N'ClosedWeekdays';
            """);
        try
        {
            var reservation = await StartAsync(first.User);
            Refused(await ConfirmAsync(first.User, Body(reservation, "Pickup", _deposit, null, date: DateOnly.Parse(estimated, CultureInfo.InvariantCulture))),
                HttpStatusCode.UnprocessableEntity, "DELIVERY_DATE_CLOSED", "The bakery is closed on the requested date.");
            Refused(await ConfirmAsync(first.User, Body(reservation, "Pickup", _deposit, null, date: after)),
                HttpStatusCode.UnprocessableEntity, "DELIVERY_DATE_CLOSED", "The bakery is closed on the requested date.");

            var next = await EstimateAsync(second.User);
            next.ShouldBe(after.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            (await ConfirmAsync(first.User, Body(reservation, "Pickup", _deposit, null))).Status.ShouldBe(HttpStatusCode.Created);
            (await database.QueryAsync($"SELECT RequestedDeliveryDate FROM dbo.Orders WHERE IDUser = {first.User}"))[0]["RequestedDeliveryDate"]
                .ShouldNotBeNull();
            (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Orders WHERE IDUser = {first.User} AND RequestedDeliveryDate = '{next}'")).ShouldBe(1);
        }
        finally
        {
            await database.ExecuteAsync($"""
                DELETE dbo.ClosedDates;
                UPDATE dbo.Configuration SET SettingValue = N'0' WHERE SettingKey = N'ClosedWeekdays';
                """);
        }
    }

    [Fact]
    public async Task A_day_takes_only_as_many_orders_as_its_limit_even_at_once()
    {
        var variant = await VariantAsync(20);
        var day = DeliveryWindow.LocalDay(DateTime.UtcNow).AddDays(9);
        var limit = await IdAsync($"SELECT COUNT(*) + 1 AS Id FROM dbo.Orders WHERE RequestedDeliveryDate = '{day:yyyy-MM-dd}' AND IDOrderStatus <> 6");
        await database.ExecuteAsync($"UPDATE dbo.Configuration SET SettingValue = N'{limit}' WHERE SettingKey = N'MaxOrdersPerDay'");
        try
        {
            var buyers = new List<(int User, string Body)>();
            for (var i = 0; i < 2; i++)
            {
                var customer = await CustomerAsync(null, (variant, 1));
                buyers.Add((customer.User, Body(await StartAsync(customer.User), "Pickup", _deposit, null, date: day)));
            }

            var replies = await Task.WhenAll(buyers.Select(buyer => ConfirmAsync(buyer.User, buyer.Body)));

            replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
            replies.Single(reply => reply.Status != HttpStatusCode.Created).Body!["error"]!["code"]!.GetValue<string>().ShouldBe("DELIVERY_DATE_FULL");
        }
        finally
        {
            await database.ExecuteAsync("UPDATE dbo.Configuration SET SettingValue = N'0' WHERE SettingKey = N'MaxOrdersPerDay'");
        }
    }

    private async Task<string> EstimateAsync(int user)
    {
        var offer = await ApiClient.GetAsync(database, $"{MethodsPath}?fulfilment=Pickup", TestTokens.Sign("Customer", Number(user)));
        return offer.Body!["estimatedDeliveryDate"]!.GetValue<string>();
    }

    [Fact]
    public async Task A_cash_order_is_taken_only_for_a_near_date()
    {
        var variant = await VariantAsync(10);
        var last = DeliveryWindow.LocalDay(DateTime.UtcNow).AddDays(15);
        var late = await CustomerAsync(null, (variant, 1));
        var onTime = await CustomerAsync(null, (variant, 1));
        var reservation = await StartAsync(late.User);

        Refused(await ConfirmAsync(late.User, Body(reservation, "Pickup", _cash, null, date: last.AddDays(1))),
            HttpStatusCode.UnprocessableEntity, "CASH_DATE_TOO_FAR", "The delivery date is too far ahead to pay in cash.");
        (await ConfirmAsync(onTime.User, Body(await StartAsync(onTime.User), "Pickup", _cash, null, date: last))).Status.ShouldBe(HttpStatusCode.Created);
        // La misma fecha se acepta pagando por depósito
        (await ConfirmAsync(late.User, Body(reservation, "Pickup", _deposit, null, date: last.AddDays(1)))).Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task The_unpaid_cash_orders_of_a_person_hold_a_limited_number_of_units()
    {
        var variant = await VariantAsync(60);
        var customer = await CustomerAsync(null, (variant, 19));
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);
        await NewCartAsync(customer.User, variant);
        // Con la unidad número 20 todavía cabe
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);

        var guest = await CustomerAsync(null, (variant, 1));
        await database.ExecuteAsync(
            $"UPDATE dbo.Users SET IsGuest = 1, Email = (SELECT Email FROM dbo.Users WHERE IDUser = {customer.User}) WHERE IDUser = {guest.User}");
        await database.ExecuteAsync($"UPDATE dbo.Configuration SET SettingValue = N'100' WHERE SettingKey = N'MaxOpenCashOrders'");
        try
        {
            var reservation = await StartAsync(guest.User);
            Refused(await ConfirmAsync(guest.User, Body(reservation, "Pickup", _cash, null)),
                HttpStatusCode.UnprocessableEntity, "CASH_UNITS_LIMIT", "The unpaid cash orders would hold more units than allowed.");
            (await ConfirmAsync(guest.User, Body(reservation, "Pickup", _deposit, null))).Status.ShouldBe(HttpStatusCode.Created);
        }
        finally
        {
            await database.ExecuteAsync($"UPDATE dbo.Configuration SET SettingValue = N'2' WHERE SettingKey = N'MaxOpenCashOrders'");
        }
    }

    [Fact]
    public async Task A_person_has_two_unpaid_cash_orders_at_most()
    {
        var variant = await VariantAsync(20);
        var customer = await CustomerAsync(null, (variant, 1));
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);
        await NewCartAsync(customer.User, variant);
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);
        await NewCartAsync(customer.User, variant);
        var reservation = await StartAsync(customer.User);

        Refused(await ConfirmAsync(customer.User, Body(reservation, "Pickup", _cash, null)),
            HttpStatusCode.UnprocessableEntity, "CASH_ORDERS_LIMIT", "There are too many cash orders waiting to be paid.");

        // Un invitado con el mismo correo es la misma persona; otra forma de pago no tiene tope; cancelar un pedido libera su lugar
        var guest = await GuestAsync(customer.User, variant);
        (await CashOrderAsync(guest)).Body!["error"]!["code"]!.GetValue<string>().ShouldBe("CASH_ORDERS_LIMIT");
        (await ConfirmAsync(customer.User, Body(reservation, "Pickup", _deposit, null))).Status.ShouldBe(HttpStatusCode.Created);
        await database.ExecuteAsync(
            $"UPDATE TOP (1) dbo.Orders SET IDOrderStatus = 6 WHERE IDUser = {customer.User} AND IDOrder IN (SELECT IDOrder FROM dbo.Payments WHERE IDPaymentMethod = {_cash})");
        await NewCartAsync(customer.User, variant);
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Two_accounts_of_one_person_confirming_at_once_do_not_pass_the_limit()
    {
        var variant = await VariantAsync(20);
        var customer = await CustomerAsync(null, (variant, 1));
        (await CashOrderAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);
        var first = await GuestAsync(customer.User, variant);
        var second = await GuestAsync(customer.User, variant);
        var bodies = new[]
        {
            (User: first, Body: Body(await StartAsync(first), "Pickup", _cash, null)),
            (User: second, Body: Body(await StartAsync(second), "Pickup", _cash, null)),
        };

        var replies = await Task.WhenAll(bodies.Select(each => ConfirmAsync(each.User, each.Body)));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Single(reply => reply.Status != HttpStatusCode.Created).Body!["error"]!["code"]!.GetValue<string>().ShouldBe("CASH_ORDERS_LIMIT");
    }

    [Fact]
    public async Task One_address_has_a_daily_cap_of_cash_orders_whatever_the_account()
    {
        // El host compartido no cuenta nunca: este usa el contador real de la base
        await using var factory = new DatabaseApiFactory(database.ConnectionString)
            .WithWebHostBuilder(host => host.UseSetting("CASH_ORDERS_PER_ADDRESS_PER_DAY", "2"));
        using var client = factory.CreateClient();
        var variant = await VariantAsync(20);
        var replies = new List<HttpResponseMessage>();

        for (var i = 0; i < 3; i++)
        {
            var user = (await CustomerAsync(null, (variant, 1))).User;
            var reservation = await StartAsync(user);
            using var request = new HttpRequestMessage(HttpMethod.Post, ConfirmPath)
            {
                Content = new StringContent(Body(reservation, "Pickup", _cash, null), System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {TestTokens.Sign("Customer", Number(user))}");
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Key());
            replies.Add(await client.SendAsync(request, TestContext.Current.CancellationToken));
        }

        replies.Select(reply => reply.StatusCode).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Created, HttpStatusCode.UnprocessableEntity]);
        (await replies[2].Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("CASH_ORDERS_LIMIT");
        replies.ForEach(reply => reply.Dispose());
    }

    private async Task<ApiWriteResponse> CashOrderAsync(int user) =>
        await ConfirmAsync(user, Body(await StartAsync(user), "Pickup", _cash, null));

    private Task NewCartAsync(int user, int variant) => database.ExecuteAsync($"""
        INSERT dbo.Carts (IDUser, Status) VALUES ({user}, N'Active');
        INSERT dbo.CartItems (IDCart, IDVariant, Quantity) VALUES (SCOPE_IDENTITY(), {variant}, 1);
        """);

    // Otra cuenta de la misma persona: la de invitado, con el correo de la primera
    private async Task<int> GuestAsync(int owner, int variant)
    {
        var guest = await CustomerAsync(null, (variant, 1));
        await database.ExecuteAsync(
            $"UPDATE dbo.Users SET IsGuest = 1, Email = (SELECT Email FROM dbo.Users WHERE IDUser = {owner}) WHERE IDUser = {guest.User}");
        return guest.User;
    }

    private static JsonNode Method(JsonNode body, int id) =>
        body["methods"]!.AsArray().Single(method => method!["idPaymentMethod"]!.GetValue<int>() == id)!;

    private static string Day(object? value) => ((DateTime)value!).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void Refused(ApiWriteResponse reply, HttpStatusCode status, string code, string message)
    {
        reply.Body!["error"]?["code"]?.GetValue<string>().ShouldBe(code);
        reply.Status.ShouldBe(status);
        reply.Body["error"]!["message"]!.GetValue<string>().ShouldBe(message);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Key() => $"prueba-cob-{Guid.NewGuid():N}";

    [Fact]
    public async Task Confirming_needs_the_current_terms_and_keeps_which_were_accepted()
    {
        var variant = await VariantAsync(50, "145.00");
        var customer = await CustomerAsync(null, (variant, 1));
        var reservation = await StartAsync(customer.User);
        var body = JsonNode.Parse(Body(reservation, "Pickup", _cash, null))!.AsObject();
        body["termsVersion"] = "2020-01-01";

        var refused = await ConfirmAsync(customer.User, body.ToJsonString());
        var created = await ConfirmAsync(customer.User, Body(reservation, "Pickup", _cash, null));

        refused.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("TERMS_NOT_ACCEPTED");
        created.Status.ShouldBe(HttpStatusCode.Created);
        var order = created.Body!["idOrder"]!.GetValue<int>();
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.PolicyAcceptances WHERE IDOrder = {order} AND IDUser = {customer.User}")).ShouldBe(1);
    }

    private string Body(int reservation, string fulfilment, int method, int? address, int? bank = null, string? notes = null, DateOnly? date = null) =>
        new JsonObject
        {
            ["idReservation"] = reservation,
            ["fulfilmentType"] = fulfilment,
            ["idAddress"] = fulfilment == "Delivery" ? address : null,
            ["idBranch"] = fulfilment == "Pickup" ? _branch : null,
            ["idPaymentMethod"] = method,
            ["termsVersion"] = ShopCart.SharedKernel.Policies.Version,
            ["idBankAccount"] = bank,
            ["deliveryNotes"] = notes,
            ["deliveryDate"] = date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        }.ToJsonString();

    [Fact]
    public async Task Reserving_does_not_wait_for_the_rows_of_other_carts()
    {
        var other = await VariantAsync(stock: 10);
        var mine = await VariantAsync(stock: 10);
        var neighbour = await CustomerAsync(null, (other, 1));
        var held = await StartAsync(neighbour.User);
        var shopper = await CustomerAsync(null, (mine, 1));
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        // Otra compra a medio camino: tiene bloqueadas su variante y su reserva
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var take = new SqlCommand($"""
            SELECT IDVariant FROM dbo.Variants WITH (UPDLOCK, ROWLOCK) WHERE IDVariant = {other};
            SELECT IDReservation FROM dbo.Reservations WITH (UPDLOCK, ROWLOCK) WHERE IDReservation = {held};
            """, connection, transaction);
        await take.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        var reserving = StartAsync(shopper.User);

        (await Task.WhenAny(reserving, Task.Delay(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))).ShouldBe(reserving);
        await reserving;
    }

    private Task<ApiWriteResponse> ConfirmAsync(int user, string body, string? key = null) =>
        ApiClient.SendAsync(database, HttpMethod.Post, ConfirmPath, TestTokens.Sign("Customer", Number(user)), body, key ?? Key());

    private async Task<int> StartAsync(int user)
    {
        var reply = await ApiClient.SendAsync(
            database, HttpMethod.Post, "/api/v1/checkout/start", TestTokens.Sign("Customer", Number(user)), null, Key());
        reply.Status.ShouldBe(HttpStatusCode.Created);
        return reply.Body!["idReservation"]!.GetValue<int>();
    }

    private Task<(int User, int Cart, int Address)> CustomerAsync(int? coupon, params (int Variant, int Quantity)[] lines) =>
        CustomerAsync(coupon, $"cliente{++_users}@cobro.test", lines);

    private async Task<(int User, int Cart, int Address)> CustomerAsync(int? coupon, string email, params (int Variant, int Quantity)[] lines)
    {
        var user = await IdAsync($"""
            INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'{email}', N'x', N'Cliente del cobro');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        var address = await IdAsync($"""
            INSERT dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
            VALUES ({user}, N'Casa', N'Ana', N'55550000', N'5a avenida 10-20', N'Guatemala', N'Guatemala');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        var cart = await IdAsync($"""
            INSERT dbo.Carts (IDUser, Status, IDCoupon) VALUES ({user}, N'Active', {(coupon is { } id ? Number(id) : "NULL")});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        foreach (var (variant, quantity) in lines)
        {
            await database.ExecuteAsync($"INSERT dbo.CartItems (IDCart, IDVariant, Quantity) VALUES ({cart}, {variant}, {quantity});");
        }

        return (user, cart, address);
    }

    private Task<int> VariantAsync(int stock, string price = "10.00", int leadDays = 0)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        return IdAsync($"""
            INSERT dbo.Products (IDCategory, Name, LeadTimeDays) VALUES ({_category}, N'Prueba cobro {suffix}', {leadDays});
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'PRUEBACOB-{suffix}', {price}, {stock});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
    }

    private Task<int> CouponAsync(string type, string value, int? total = null, int? perCustomer = null) => IdAsync($"""
        INSERT dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, PerCustomerUsageLimit)
        VALUES (N'PRUEBACOBRO{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}', N'{type}', {value}, 0, '2020-01-01', '2090-01-01',
                {(total is { } t ? Number(t) : "NULL")}, {(perCustomer is { } p ? Number(p) : "NULL")});
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private Task<int> MethodAsync(string kind, bool delivery) => IdAsync($"""
        DECLARE @id INT = (SELECT ISNULL(MAX(IDPaymentMethod), 0) + 1 FROM dbo.PaymentMethods);
        INSERT dbo.PaymentMethods (IDPaymentMethod, Code, Name, Kind, Title, AppliesToDelivery, AppliesToPickup)
        VALUES (@id, CONCAT(N'PRUEBACOBRO', @id), CONCAT(N'Prueba cobro ', @id), N'{kind}', CONCAT(N'Prueba cobro ', @id), {(delivery ? 1 : 0)}, 1);
        SELECT @id AS Id;
        """);

    // Lo que dejó un pedido, sin lo que lo distingue del de otra persona: identificadores, número e instantes
    private async Task<string> SnapshotAsync(int user)
    {
        var rows = await database.QueryAsync($"""
            DECLARE @order INT = (SELECT IDOrder FROM dbo.Orders WHERE IDUser = {user});
            SELECT Line = CONCAT_WS(N'|', N'order', IDOrderStatus, IDCoupon, CouponCode, DeliveryRecipient, DeliveryPhone, DeliveryLine1,
                   DeliveryMunicipality, DeliveryDepartment, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress, DeliveryNotes,
                   RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat) FROM dbo.Orders WHERE IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'line', IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, Inscription)
                      FROM dbo.OrderLines WHERE IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'payment', p.IDPaymentMethod, p.IDPaymentStatus, p.Amount, d.IDBankAccount)
                      FROM dbo.Payments AS p LEFT JOIN dbo.PaymentDeposits AS d ON d.IDPayment = p.IDPayment WHERE p.IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'paid', h.IDNewStatus, h.Source, h.Comment) FROM dbo.PaymentStatusHistory AS h
                      JOIN dbo.Payments AS p ON p.IDPayment = h.IDPayment WHERE p.IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'history', IDNewStatus, Comment) FROM dbo.OrderStatusHistory WHERE IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'coupon', IDCoupon, DiscountAmount) FROM dbo.CouponUsages WHERE IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'reservation', r.Status, CASE WHEN r.ExpiresAt = p.ExpiresAt THEN 1 ELSE 0 END)
                      FROM dbo.Reservations AS r JOIN dbo.Payments AS p ON p.IDOrder = r.IDOrder WHERE r.IDOrder = @order
            UNION ALL SELECT CONCAT_WS(N'|', N'cart', Status) FROM dbo.Carts WHERE IDUser = {user}
            UNION ALL SELECT CONCAT_WS(N'|', N'audit', Module, EntityName, Action,
                             JSON_MODIFY(JSON_MODIFY(JSON_MODIFY(NewValue, '$.IDOrder', 0), '$.OrderNumber', N''), '$.IDPayment', 0))
                      FROM dbo.AuditLog WHERE IDUser = {user} AND EntityName = N'Order'
            """);
        return string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));
    }

    private async Task<int> IdAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;
}
