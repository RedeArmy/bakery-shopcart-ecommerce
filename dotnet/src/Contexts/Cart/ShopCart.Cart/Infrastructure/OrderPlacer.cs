using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Features;
using ShopCart.PersistenceKernel;
using ShopCart.Pricing.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Cart.Infrastructure;

/// <summary>Lo que se pide al confirmar, ya validado en su forma.</summary>
internal sealed record OrderRequest(
    int UserId,
    int ReservationId,
    string Fulfilment,
    int? AddressId,
    int? BranchId,
    DateOnly? DeliveryDate,
    string? DeliveryNotes,
    MethodRow Method,
    IPaymentKindRule Kind,
    int? BankAccountId,
    string StoredKey);

internal sealed record PlacedOrder(int OrderId, int PaymentId, string OrderNumber, DateTime PaymentExpiresAt);

internal sealed record ReservationState(int CartId, string Status, DateTime ExpiresAt, int? OrderId);

internal sealed record SoldLine(int Position, int Id, decimal Price, decimal Discount, decimal Total);

internal sealed record WrittenTotals(decimal Total, decimal Discount);

internal sealed record Destination(string? Recipient, string? Phone, string? Line1, string? Municipality, string? Department, string? BranchName, string? BranchAddress);

/// <summary>
/// Crea el pedido pendiente de pago en una sola transacción, con las reglas de <c>SP_Orders_CreateOrder</c>: los importes se
/// recalculan aquí, nunca llegan del cliente. Los bloqueos van en su orden (reserva, cupón de la persona, cupón) para que quien
/// siga usando el procedimiento no se espere en círculo.
/// </summary>
internal sealed class OrderPlacer(CartDbContext database, CartReader carts, CheckoutReader checkout)
{
    // Estados de la semilla: pedido pendiente de pago y pago pendiente
    private const byte Pending = 1;

    private static readonly AuditSubject Orders = new("Orders", "Order");

    public Task<Result<PlacedOrder>> PlaceAsync(OrderRequest request, DateTime now, CancellationToken cancellationToken) =>
        database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var result = await CreateAsync(request, now, cancel);
            if (result.IsSuccess)
            {
                await database.SaveChangesAsync(cancel);
                await transaction.CommitAsync(cancel);
            }

            return result;
        }, cancellationToken);

    private async Task<Result<PlacedOrder>> CreateAsync(OrderRequest request, DateTime now, CancellationToken cancellationToken)
    {
        // El bloqueo de la reserva serializa dos solicitudes sobre ella (doble clic): la segunda ve el pedido de la primera. La
        // pertenencia va en la condición, así que la reserva de otra persona responde como una inexistente
        var reservation = (await database.Database.SqlQuery<ReservationState>($"""
            SELECT IDCart AS CartId, Status, ExpiresAt, IDOrder AS OrderId FROM dbo.Reservations WITH (UPDLOCK, ROWLOCK)
            WHERE IDReservation = {request.ReservationId} AND IDUser = {request.UserId}
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        if (reservation is null)
        {
            return Fail(CheckoutRules.ReservationNotFound);
        }

        var isUnnamedGuest = await ExistsAsync(database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM dbo.Users WHERE IDUser = {request.UserId} AND IsGuest = 1 AND Email LIKE N'%@guest.invalid'
            """), cancellationToken);
        if (isUnnamedGuest)
        {
            return Fail(CheckoutRules.GuestContactRequired);
        }

        if (reservation.OrderId is { } existing)
        {
            return await ReplayAsync(existing, request.StoredKey, cancellationToken);
        }

        if (reservation.Status != "Active" || reservation.ExpiresAt <= now)
        {
            return Fail(CheckoutRules.ReservationExpired);
        }

        if (await CartDiffersAsync(reservation.CartId, request, cancellationToken))
        {
            return Fail(CheckoutRules.CartChanged);
        }

        var coupons = await database.Database.SqlQuery<int?>($"SELECT IDCoupon AS Value FROM dbo.Carts WHERE IDCart = {reservation.CartId}")
            .ToListAsync(cancellationToken);
        var couponId = coupons.Single();
        var cart = await carts.LoadAsync(new CartHeader(reservation.CartId, request.UserId, null), cancellationToken);
        if (cart.Lines.Any(line => !line.IsActive))
        {
            return Fail(CheckoutRules.UnitsGone);
        }

        var destination = await DestinationAsync(request, cancellationToken);
        if (destination is null)
        {
            return Fail(request.Fulfilment == "Pickup" ? CheckoutRules.BranchNotFound : CheckoutRules.AddressNotFound);
        }

        // La fecha la define el sistema; una enviada por una llamada anterior se sigue validando contra la anticipación
        var settings = await checkout.SettingsAsync(cancellationToken);
        var leadDays = await checkout.LeadDaysAsync(reservation.CartId, cancellationToken);
        var today = DeliveryWindow.LocalDay(now);
        // Con cupo por día, dos confirmaciones a la vez no pueden llevarse el mismo último lugar
        if (settings.MaxOrdersPerDay > 0 && !await LockCalendarAsync(cancellationToken))
        {
            return Fail(CheckoutRules.CalendarBusy);
        }

        var calendar = await checkout.CalendarAsync(settings, leadDays, now, cancellationToken);
        var delivery = request.DeliveryDate ?? DeliveryWindow.EstimatedDate(leadDays, now, settings, calendar);
        if (delivery < today.AddDays(leadDays))
        {
            return Fail(CheckoutRules.DateTooSoon);
        }

        if (delivery > DeliveryWindow.LatestDate(leadDays, now, settings))
        {
            return Fail(CheckoutRules.DateTooFar);
        }

        if (calendar.Refusal(delivery) is { } unavailable)
        {
            return Fail(unavailable);
        }

        var expiry = await PaymentExpiryAsync(request, delivery, leadDays, now, settings, cancellationToken);
        if (!expiry.IsSuccess)
        {
            return Fail(expiry.Error);
        }

        if (request.Kind.HoldsStockUnpaid)
        {
            if (delivery > DeliveryWindow.LatestCashDate(leadDays, now, settings))
            {
                return Fail(CheckoutRules.CashDateTooFar);
            }

            var units = cart.Lines.Sum(line => line.Quantity);
            var full = await LimitUnpaidCashAsync(request.UserId, units, settings, cancellationToken);
            if (full is not null)
            {
                return Fail(full);
            }
        }

        if (couponId is not null)
        {
            var refused = await LockCouponAsync(couponId.Value, request.UserId, cancellationToken);
            if (refused is not null)
            {
                return Fail(refused);
            }

            // Se lee después del bloqueo: quien esperaba ya ve el uso de quien pasó primero
            cart = await carts.LoadAsync(new CartHeader(reservation.CartId, request.UserId, couponId), cancellationToken);
        }

        var lines = CartView.Priced(cart);
        var terms = CartReader.TermsOf(cart.Coupon);
        var totals = CartPricing.Price(lines, terms, cart.CustomerUses, Math.Clamp(cart.VatRate, 0, 100), now);
        if (totals.CouponReason is { } reason && CouponRules.RejectionOf(reason) is { } rejection)
        {
            return Fail(new DomainError(rejection.Code, rejection.Message));
        }

        // Un pago de cero no existe (CK_Payments_Amount): un cupón que cubra completo el carrito no se admite como pedido
        if (totals.TotalCents <= 0)
        {
            return Fail(CheckoutRules.NothingToPay);
        }

        if (couponId is not null && !await CountUseAsync(couponId.Value, now, cancellationToken))
        {
            return Fail(new DomainError("COUPON_EXHAUSTED", "The coupon has reached its usage limit."));
        }

        var discounts = terms is null
            ? []
            : CartPricing.Allocate(lines, terms).Lines.ToDictionary(line => line.Id, line => line.DiscountCents);
        var orderId = await InsertOrderAsync(request, couponId, cart.Coupon?.Code, destination, delivery, totals, now, cancellationToken);
        var number = $"PED-{today.Year}-{orderId:D6}";
        await database.Database.ExecuteSqlAsync($"UPDATE dbo.Orders SET OrderNumber = {number} WHERE IDOrder = {orderId}", cancellationToken);
        var written = await InsertLinesAsync(orderId, cart.Lines, discounts, cancellationToken);
        if (written.Total != Amount(totals.SubtotalCents - totals.DiscountCents) || written.Discount != Amount(totals.DiscountCents))
        {
            return Fail(CheckoutRules.LinesMismatch);
        }

        if (couponId is not null)
        {
            await database.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.CouponUsages (IDCoupon, IDUser, IDOrder, DiscountAmount, CreatedAt)
                VALUES ({couponId}, {request.UserId}, {orderId}, {Amount(totals.DiscountCents)}, {now})
                """, cancellationToken);
        }

        var paymentId = await InsertPaymentAsync(request, orderId, Amount(totals.TotalCents), expiry.Value, now, cancellationToken);
        if (paymentId is null)
        {
            return Fail(CheckoutRules.KeyInUse);
        }

        await RecordPaymentAsync(request, orderId, paymentId.Value, now, cancellationToken);

        // La reserva pasa a ser del pedido y vence cuando vence el pago. La existencia física no baja hasta que el pago se confirma
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.Reservations SET IDOrder = {orderId}, ExpiresAt = {expiry.Value} WHERE IDReservation = {request.ReservationId}", cancellationToken);
        await database.Database.ExecuteSqlAsync(
            $"UPDATE dbo.Carts SET Status = N'Converted', LastActivityAt = {now} WHERE IDCart = {reservation.CartId}", cancellationToken);

        database.Record(request.UserId, Orders, orderId, "Create", null, new
        {
            IDOrder = orderId,
            OrderNumber = number,
            IDCoupon = couponId,
            CouponCode = cart.Coupon?.Code,
            Subtotal = CartView.Text(totals.SubtotalCents),
            Discount = CartView.Text(totals.DiscountCents),
            Total = CartView.Text(totals.TotalCents),
            RequestedDeliveryDate = delivery.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            FulfilmentType = request.Fulfilment,
            IDBranch = request.BranchId,
            IDPaymentMethod = request.Method.Id,
            IDPayment = paymentId.Value,
        });
        await database.EnqueueAsync(OutboxKinds.OrderPlaced, orderId, cancellationToken);
        return Result.Success(new PlacedOrder(orderId, paymentId.Value, number, expiry.Value));
    }

    private static Result<PlacedOrder> Fail(DomainError error) => Result.Failure<PlacedOrder>(error);

    private static decimal Amount(long cents) => cents / 100m;

    private static async Task<bool> ExistsAsync(IQueryable<int> query, CancellationToken cancellationToken) =>
        (await query.ToListAsync(cancellationToken)).Count > 0;

    // Repetir la creación con la misma llave devuelve el mismo pedido: la idempotencia no depende solo del filtro
    private async Task<Result<PlacedOrder>> ReplayAsync(int orderId, string storedKey, CancellationToken cancellationToken)
    {
        var order = (await database.Database.SqlQuery<PlacedOrder>($"""
            SELECT o.IDOrder AS OrderId, p.IDPayment AS PaymentId, o.OrderNumber, p.ExpiresAt AS PaymentExpiresAt
            FROM dbo.Payments AS p JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            WHERE p.IDOrder = {orderId} AND p.IdempotencyKey = {storedKey}
            """).ToListAsync(cancellationToken)).SingleOrDefault();
        return order is null ? Fail(CheckoutRules.ReservationTaken) : Result.Success(order);
    }

    // Cambiar el carrito ya libera la reserva, así que esto es una red de seguridad
    private async Task<bool> CartDiffersAsync(int cartId, OrderRequest request, CancellationToken cancellationToken) =>
        await ExistsAsync(database.Database.SqlQuery<int>($"""
            SELECT 1 AS Value
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Carts WHERE IDCart = {cartId} AND IDUser = {request.UserId} AND Status = N'Active')
               OR EXISTS (SELECT IDVariant, Quantity FROM dbo.CartItems WHERE IDCart = {cartId}
                          EXCEPT SELECT IDVariant, Quantity FROM dbo.ReservationLines WHERE IDReservation = {request.ReservationId})
               OR EXISTS (SELECT IDVariant, Quantity FROM dbo.ReservationLines WHERE IDReservation = {request.ReservationId}
                          EXCEPT SELECT IDVariant, Quantity FROM dbo.CartItems WHERE IDCart = {cartId})
            """), cancellationToken);

    private async Task<Destination?> DestinationAsync(OrderRequest request, CancellationToken cancellationToken) =>
        request.Fulfilment == "Pickup"
            ? (await database.Database.SqlQuery<Destination>($"""
                SELECT CAST(NULL AS NVARCHAR(120)) AS Recipient, CAST(NULL AS NVARCHAR(20)) AS Phone, CAST(NULL AS NVARCHAR(200)) AS Line1,
                       CAST(NULL AS NVARCHAR(80)) AS Municipality, CAST(NULL AS NVARCHAR(80)) AS Department, Name AS BranchName,
                       CONCAT(Line1, N', ', Municipality, N', ', Department) AS BranchAddress
                FROM dbo.Branches WHERE IDBranch = {request.BranchId} AND IsActive = 1
                """).ToListAsync(cancellationToken)).SingleOrDefault()
            : (await database.Database.SqlQuery<Destination>($"""
                SELECT Recipient, Phone, Line1, Municipality, Department,
                       CAST(NULL AS NVARCHAR(80)) AS BranchName, CAST(NULL AS NVARCHAR(300)) AS BranchAddress
                FROM dbo.Addresses WHERE IDAddress = {request.AddressId} AND IDUser = {request.UserId} AND IsActive = 1
                """).ToListAsync(cancellationToken)).SingleOrDefault();

    // El plazo lo pone la regla del tipo de pago
    private async Task<Result<DateTime>> PaymentExpiryAsync(
        OrderRequest request, DateOnly delivery, int leadDays, DateTime now, CheckoutSettings settings, CancellationToken cancellationToken)
    {
        // La cuenta es informativa: si llega una (llamadas anteriores) debe existir
        if (request.BankAccountId is { } bank && !await ExistsAsync(
                database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.BankAccounts WHERE IDBankAccount = {bank} AND IsActive = 1"),
                cancellationToken))
        {
            return Result.Failure<DateTime>(CheckoutRules.BankAccountNotFound);
        }

        var hasAccount = await ExistsAsync(
            database.Database.SqlQuery<int>($"SELECT TOP (1) 1 AS Value FROM dbo.BankAccounts WHERE IsActive = 1"), cancellationToken);
        return request.Kind.Deadline(new PaymentTiming(delivery, leadDays, now, settings, hasAccount));
    }

    // Un solo bloqueo para el calendario entero, hasta que termina la transacción: la fecha se decide y se ocupa sin que otra se cuele
    private async Task<bool> LockCalendarAsync(CancellationToken cancellationToken) =>
        (await database.Database.SqlQuery<int>($"""
            DECLARE @result INT;
            EXEC @result = sp_getapplock @Resource = N'DeliveryCalendar', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result AS Value;
            """).ToListAsync(cancellationToken))[0] >= 0;

    // Se cuenta por persona (la clave del correo) y no por cuenta, así que una cuenta de invitado nueva con el mismo correo no reinicia
    // el tope. El bloqueo hace que dos confirmaciones a la vez no pasen las dos. Cuenta los pagos pendientes de pedidos sin cancelar
    private async Task<DomainError?> LimitUnpaidCashAsync(int userId, int units, CheckoutSettings settings, CancellationToken cancellationToken)
    {
        var locked = (await database.Database.SqlQuery<int>($"""
            DECLARE @resource NVARCHAR(100) = CONCAT(N'OpenOrders:', CONVERT(VARCHAR(64), HASHBYTES('SHA2_256',
              ISNULL((SELECT EmailKey FROM dbo.VW_User_EmailKeys WHERE IDUser = {userId}), CAST({userId} AS NVARCHAR(20)))), 2)), @result INT;
            EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result AS Value;
            """).ToListAsync(cancellationToken))[0];
        if (locked < 0)
        {
            return CheckoutRules.TooManyCashOrders;
        }

        // Estados de la semilla: 1 = pago pendiente, 6 = pedido cancelado
        var open = (await database.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS Value
            FROM dbo.Payments AS p
            JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
            JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
            JOIN dbo.VW_User_EmailKeys AS buyer ON buyer.IDUser = o.IDUser
            WHERE m.Kind = N'Cash' AND p.IDPaymentStatus = 1 AND o.IDOrderStatus <> 6
              AND buyer.EmailKey = (SELECT EmailKey FROM dbo.VW_User_EmailKeys WHERE IDUser = {userId})
            """).ToListAsync(cancellationToken))[0];
        if (open >= settings.MaxOpenCashOrders)
        {
            return CheckoutRules.TooManyCashOrders;
        }

        // El tope de pedidos no basta: uno solo podría apartar todas las existencias
        var held = (await database.Database.SqlQuery<int>($"""
            SELECT ISNULL(SUM(l.Quantity), 0) AS Value
            FROM dbo.OrderLines AS l
            WHERE l.IDOrder IN (
              SELECT o.IDOrder
              FROM dbo.Payments AS p
              JOIN dbo.PaymentMethods AS m ON m.IDPaymentMethod = p.IDPaymentMethod
              JOIN dbo.Orders AS o ON o.IDOrder = p.IDOrder
              JOIN dbo.VW_User_EmailKeys AS buyer ON buyer.IDUser = o.IDUser
              WHERE m.Kind = N'Cash' AND p.IDPaymentStatus = 1 AND o.IDOrderStatus <> 6
                AND buyer.EmailKey = (SELECT EmailKey FROM dbo.VW_User_EmailKeys WHERE IDUser = {userId}))
            """).ToListAsync(cancellationToken))[0];
        return held + units > settings.MaxCashOrderUnits ? CheckoutRules.TooManyCashUnits : null;
    }

    // El bloqueo es de la persona (la clave del correo) y no de la cuenta, con el mismo recurso que usaba el procedimiento
    private async Task<DomainError?> LockCouponAsync(int couponId, int userId, CancellationToken cancellationToken)
    {
        if (await ExistsAsync(database.Database.SqlQuery<int>($"SELECT 1 AS Value FROM dbo.Users WHERE IDUser = {userId} AND IsGuest = 1"), cancellationToken))
        {
            return CartRules.AccountRequired;
        }

        var locked = (await database.Database.SqlQuery<int>($"""
            DECLARE @resource NVARCHAR(100) = CONCAT(N'Coupon:', {couponId}, N':', CONVERT(VARCHAR(64), HASHBYTES('SHA2_256',
              ISNULL((SELECT EmailKey FROM dbo.VW_User_EmailKeys WHERE IDUser = {userId}), CAST({userId} AS NVARCHAR(20)))), 2)), @result INT;
            EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result AS Value;
            """).ToListAsync(cancellationToken))[0];
        return locked < 0 ? CheckoutRules.CouponBusy : null;
    }

    // El UPDATE condicional es atómico: dos pedidos que se disputan el último uso no pasan los dos
    private async Task<bool> CountUseAsync(int couponId, DateTime now, CancellationToken cancellationToken) =>
        await database.Database.ExecuteSqlAsync($"""
            UPDATE dbo.Coupons SET UsageCount = UsageCount + 1
            WHERE IDCoupon = {couponId} AND IsActive = 1 AND {now} BETWEEN StartsAt AND EndsAt
              AND (TotalUsageLimit IS NULL OR UsageCount < TotalUsageLimit)
            """, cancellationToken) == 1;

    // El número sale del identificador, que no se conoce hasta insertar: entra con uno provisional único y se completa enseguida
    private async Task<int> InsertOrderAsync(
        OrderRequest request, int? couponId, string? couponCode, Destination destination, DateOnly delivery, CartTotals totals, DateTime now,
        CancellationToken cancellationToken)
    {
        var provisional = $"TMP-{Guid.NewGuid():N}"[..20];
        var requested = delivery.ToDateTime(TimeOnly.MinValue);
        return (await database.Database.SqlQuery<int>($"""
            INSERT INTO dbo.Orders
              (OrderNumber, IDUser, IDOrderStatus, IDCoupon, CouponCode, DeliveryRecipient, DeliveryPhone, DeliveryLine1,
               DeliveryMunicipality, DeliveryDepartment, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress, DeliveryNotes,
               RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, CreatedAt)
            VALUES
              ({provisional}, {request.UserId}, {Pending}, {couponId}, {couponCode}, {destination.Recipient}, {destination.Phone}, {destination.Line1},
               {destination.Municipality}, {destination.Department}, {request.Fulfilment}, {request.BranchId}, {destination.BranchName},
               {destination.BranchAddress}, {request.DeliveryNotes}, {requested}, {Amount(totals.SubtotalCents)},
               {Amount(totals.DiscountCents)}, 0, {Amount(totals.TotalCents)}, {Amount(totals.BaseCents)}, {Amount(totals.VatCents)}, {now});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
            """).ToListAsync(cancellationToken))[0];
    }

    // Las líneas guardan lo que se vendió (SKU, nombre, atributos, precio) y su parte del descuento. Van en una sola instrucción para
    // no alargar con el tamaño del carrito el tiempo que se mantienen los bloqueos, y en el orden del carrito. Devuelve lo que sumó lo
    // escrito, sin volver a leer la tabla (releerla provocaba interbloqueos). OUTPUT va a una variable porque la tabla tiene triggers
    private async Task<WrittenTotals> InsertLinesAsync(
        int orderId, IReadOnlyList<LineRow> lines, IReadOnlyDictionary<int, long> discounts, CancellationToken cancellationToken)
    {
        var sold = JsonSerializer.Serialize(lines.Select((line, position) =>
        {
            var discount = Amount(discounts.GetValueOrDefault(line.Id));
            return new SoldLine(position, line.Id, line.Price, discount, (line.Price * line.Quantity) - discount);
        }));
        return (await database.Database.SqlQuery<WrittenTotals>($"""
            SET NOCOUNT ON;
            DECLARE @written TABLE (LineTotal DECIMAL(18, 2), LineDiscount DECIMAL(18, 2));
            INSERT INTO dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineDiscount, LineTotal, Inscription)
            OUTPUT inserted.LineTotal, inserted.LineDiscount INTO @written
            SELECT {orderId}, v.IDVariant, p.IDCategory, v.SKU, p.Name, LEFT(ISNULL(attr.Text, N''), 200), ci.Quantity, sold.Price,
                   sold.Discount, sold.Total, ci.Inscription
            FROM OPENJSON({sold}) WITH (Position INT, Id INT, Price DECIMAL(18, 2), Discount DECIMAL(18, 2), Total DECIMAL(18, 2)) AS sold
            JOIN dbo.CartItems AS ci ON ci.IDCartItem = sold.Id
            JOIN dbo.Variants AS v ON v.IDVariant = ci.IDVariant
            JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct
            OUTER APPLY (
              SELECT Text = STRING_AGG(CONCAT(at.Name, N': ', va.Value), N'; ') WITHIN GROUP (ORDER BY at.Name)
              FROM dbo.VariantAttributes AS va JOIN dbo.Attributes AS at ON at.IDAttribute = va.IDAttribute
              WHERE va.IDVariant = v.IDVariant
            ) AS attr
            ORDER BY sold.Position;
            SELECT Total = ISNULL(SUM(LineTotal), 0), Discount = ISNULL(SUM(LineDiscount), 0) FROM @written;
            """).ToListAsync(cancellationToken))[0];
    }

    // La llave tiene un índice único: si otra solicitud con la misma llave llega a otra reserva, aquí choca. Nulo en ese caso
    private async Task<int?> InsertPaymentAsync(
        OrderRequest request, int orderId, decimal total, DateTime expiresAt, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            return (await database.Database.SqlQuery<int>($"""
                INSERT INTO dbo.Payments (IDOrder, IDPaymentMethod, IDPaymentStatus, Amount, IdempotencyKey, ExpiresAt, CreatedAt)
                VALUES ({orderId}, {request.Method.Id}, {Pending}, {total}, {request.StoredKey}, {expiresAt}, {now});
                SELECT CAST(SCOPE_IDENTITY() AS INT) AS Value;
                """).ToListAsync(cancellationToken))[0];
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            return null;
        }
    }

    private async Task RecordPaymentAsync(OrderRequest request, int orderId, int paymentId, DateTime now, CancellationToken cancellationToken)
    {
        if (request.Kind.UsesBankAccount)
        {
            await database.Database.ExecuteSqlAsync(
                $"INSERT INTO dbo.PaymentDeposits (IDPayment, IDBankAccount) VALUES ({paymentId}, {request.BankAccountId})", cancellationToken);
        }

        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PaymentStatusHistory (IDPayment, IDPreviousStatus, IDNewStatus, IDUser, Source, CreatedAt, Comment)
            VALUES ({paymentId}, NULL, {Pending}, {request.UserId}, N'Customer', {now}, N'Payment created with the order')
            """, cancellationToken);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.OrderStatusHistory (IDOrder, IDPreviousStatus, IDNewStatus, IDUser, CreatedAt, Comment)
            VALUES ({orderId}, NULL, {Pending}, {request.UserId}, {now}, N'Order created')
            """, cancellationToken);
        // La versión ya se comprobó al recibir la solicitud: queda junto al pedido, con la misma hora
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO dbo.PolicyAcceptances (IDUser, IDOrder, Version, AcceptedAt)
            VALUES ({request.UserId}, {orderId}, {Policies.Version}, {now})
            """, cancellationToken);
    }
}
