// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Apartar las unidades del carrito al empezar el cobro. Lo que escribe .NET se compara con lo que escribía
/// SP_Inventory_ReserveStock, que la base de pruebas conserva como referencia, y se prueba con solicitudes simultáneas.
/// </summary>
[Trait("Category", "Database")]
public sealed class CheckoutStartTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/checkout/start";

    private const string Cleanup = """
        DECLARE @users TABLE (IDUser INT PRIMARY KEY);
        INSERT @users SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@reserva.test';
        DELETE FROM dbo.ReservationLines WHERE IDReservation IN (SELECT IDReservation FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM @users));
        DELETE FROM dbo.Reservations WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM @users));
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBARES%' AND IDStockVariant IS NOT NULL;
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBARES%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba reserva%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba reserva%';
        DELETE FROM dbo.Users WHERE IDUser IN (SELECT IDUser FROM @users);
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-res-%';
        """;

    private string? _minutesBefore;
    private int _category;
    private int _users;

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        _minutesBefore = (await database.QueryAsync("SELECT SettingValue AS V FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes'"))
            .SingleOrDefault()?["V"] as string;
        await SetMinutesAsync("15");
        _category = await IdAsync("INSERT dbo.Categories (Name) VALUES (N'Prueba reserva'); SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;");
    }

    public async ValueTask DisposeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await SetMinutesAsync(_minutesBefore);
    }

    [Fact]
    public async Task Holds_the_units_like_the_procedure()
    {
        // Dos sueltas y tres paquetes de seis de la misma existencia, más otro producto
        var (unit, pack) = await PackedVariantAsync(100);
        var other = await VariantAsync(10);
        var reference = await CustomerAsync((unit, 2), (pack, 3), (other, 4));
        await database.ExecuteAsync($"""
            DECLARE @id INT;
            EXEC dbo.SP_Inventory_ReserveStock @IDUser = {reference.User}, @IDCart = {reference.Cart}, @IDReservation = @id OUTPUT;
            """);
        var customer = await CustomerAsync((unit, 2), (pack, 3), (other, 4));

        var reply = await StartAsync(customer.User);

        reply.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", Path, 201, reply.Body).ShouldBeEmpty();
        (await SnapshotAsync(customer.User)).ShouldBe(await SnapshotAsync(reference.User));
        (await ReservedAsync(unit)).ShouldBe(40);
        (await ReservedAsync(other)).ShouldBe(8);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Reservations WHERE IDReservation = {reply.Body!["idReservation"]!.GetValue<int>()} AND IDUser = {customer.User}")).ShouldBe(1);
    }

    [Fact]
    public async Task Starting_again_replaces_the_reservation()
    {
        var variant = await VariantAsync(10);
        var customer = await CustomerAsync((variant, 3));
        (await StartAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);

        var again = await StartAsync(customer.User);

        again.Status.ShouldBe(HttpStatusCode.Created);
        (await ReservedAsync(variant)).ShouldBe(3);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Reservations WHERE IDUser = {customer.User} AND Status = N'Active'")).ShouldBe(1);
    }

    [Fact]
    public async Task Whoever_holds_the_last_units_is_told_the_line_is_unavailable_as_before()
    {
        // Como con SP_Cart_Get, la comprobación previa no cuenta la reserva propia: se conserva el comportamiento
        var variant = await VariantAsync(3);
        var customer = await CustomerAsync((variant, 3));
        (await StartAsync(customer.User)).Status.ShouldBe(HttpStatusCode.Created);

        var again = await StartAsync(customer.User);

        Refused(again, HttpStatusCode.Conflict, "CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");
        (await ReservedAsync(variant)).ShouldBe(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refuses_an_empty_cart(bool withCart)
    {
        var customer = withCart ? (await CustomerAsync()).User : await UserAsync();

        var reply = await StartAsync(customer);

        Refused(reply, HttpStatusCode.UnprocessableEntity, "CART_EMPTY", "The cart has no items");
    }

    [Fact]
    public async Task Refuses_a_line_without_enough_units_and_holds_nothing()
    {
        var plenty = await VariantAsync(10);
        var scarce = await VariantAsync(1);
        var customer = await CustomerAsync((plenty, 2), (scarce, 2));

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.Conflict, "CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");
        (await ReservedAsync(plenty)).ShouldBe(0);
    }

    [Fact]
    public async Task Two_packagings_that_together_exceed_the_stock_hold_nothing()
    {
        // Cada línea por separado cabe en las 10 unidades, pero entre las dos piden 14
        var (unit, pack) = await PackedVariantAsync(10);
        var customer = await CustomerAsync((unit, 8), (pack, 1));

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.Conflict, "CONFLICT", "One or more units are no longer available.");
        (await ReservedAsync(unit)).ShouldBe(0);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Reservations WHERE IDUser = {customer.User}")).ShouldBe(0);
    }

    [Fact]
    public async Task Units_held_by_someone_else_are_not_available()
    {
        var variant = await VariantAsync(5);
        (await StartAsync((await CustomerAsync((variant, 4))).User)).Status.ShouldBe(HttpStatusCode.Created);
        var customer = await CustomerAsync((variant, 2));

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.Conflict, "CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");
        (await ReservedAsync(variant)).ShouldBe(4);
    }

    [Theory]
    [InlineData("UPDATE p SET IsActive = 0 FROM dbo.Products AS p JOIN dbo.Variants AS v ON v.IDProduct = p.IDProduct WHERE v.IDVariant = {0}; UPDATE dbo.Variants SET IsActive = 0 WHERE IDVariant = {0};")]
    [InlineData("UPDATE dbo.Variants SET IsActive = 0 WHERE IDVariant = {0};")]
    public async Task A_line_that_stopped_being_sold_is_not_held(string withdraw)
    {
        var (_, pack) = await PackedVariantAsync(30);
        var customer = await CustomerAsync((pack, 1));
        await database.ExecuteAsync(string.Format(CultureInfo.InvariantCulture, withdraw, pack));

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.Conflict, "CART_HAS_UNAVAILABLE_LINES", "A line of the cart can no longer be bought");
    }

    [Fact]
    public async Task Packs_are_still_held_after_the_variant_that_keeps_their_stock_stops_being_sold()
    {
        var (unit, pack) = await PackedVariantAsync(30);
        var customer = await CustomerAsync((pack, 2));
        await database.ExecuteAsync($"UPDATE dbo.Variants SET IsActive = 0 WHERE IDVariant = {unit}");

        var reply = await StartAsync(customer.User);

        reply.Status.ShouldBe(HttpStatusCode.Created);
        (await ReservedAsync(unit)).ShouldBe(12);
    }

    [Fact]
    public async Task A_guest_cannot_hold_a_product_that_became_made_to_order()
    {
        var variant = await VariantAsync(10);
        var customer = await CustomerAsync((variant, 1));
        await database.ExecuteAsync($"""
            UPDATE dbo.Users SET IsGuest = 1 WHERE IDUser = {customer.User};
            UPDATE p SET LeadTimeDays = 2 FROM dbo.Products AS p JOIN dbo.Variants AS v ON v.IDProduct = p.IDProduct WHERE v.IDVariant = {variant};
            """);

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED", "Made-to-order products and personalisation need an account.");
    }

    [Fact]
    public async Task Stops_when_the_window_is_not_configured()
    {
        var variant = await VariantAsync(10);
        var customer = await CustomerAsync((variant, 1));
        await SetMinutesAsync(null);

        var reply = await StartAsync(customer.User);

        Refused(reply, HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION", "The reservation window is not configured.");
    }

    [Fact]
    public async Task Only_a_customer_with_a_key_can_start()
    {
        var user = await UserAsync();

        var staff = await StartAsync(user, "Operator");
        var withoutKey = await ApiClient.SendAsync(database, HttpMethod.Post, Path, TestTokens.Sign("Customer", Text(user)));

        staff.Status.ShouldBe(HttpStatusCode.Forbidden);
        withoutKey.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Ten_customers_after_the_last_unit_leave_one_holder()
    {
        var variant = await VariantAsync(1);
        var customers = new List<int>();
        for (var i = 0; i < 10; i++)
        {
            customers.Add((await CustomerAsync((variant, 1))).User);
        }

        var replies = await Task.WhenAll(customers.Select(user => StartAsync(user)));

        replies.Count(reply => reply.Status == HttpStatusCode.Created).ShouldBe(1);
        replies.Count(reply => reply.Status == HttpStatusCode.Conflict).ShouldBe(9);
        (await ReservedAsync(variant)).ShouldBe(1);
    }

    [Fact]
    public async Task Carts_that_cross_each_other_do_not_deadlock()
    {
        var first = await VariantAsync(100);
        var second = await VariantAsync(100);
        var customers = new List<int>();
        for (var i = 0; i < 20; i++)
        {
            customers.Add((await CustomerAsync(i % 2 == 0 ? [(first, 1), (second, 1)] : [(second, 1), (first, 1)])).User);
        }

        var replies = await Task.WhenAll(customers.Select(user => StartAsync(user)));

        replies.Select(reply => reply.Status).ShouldAllBe(status => status == HttpStatusCode.Created);
        (await ReservedAsync(first)).ShouldBe(20);
        (await ReservedAsync(second)).ShouldBe(20);
    }

    [Fact]
    public async Task Ten_simultaneous_starts_of_one_cart_leave_one_reservation()
    {
        var variant = await VariantAsync(100);
        var customer = await CustomerAsync((variant, 5));

        var replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => StartAsync(customer.User)));

        replies.Select(reply => reply.Status).ShouldAllBe(status => status == HttpStatusCode.Created);
        (await ReservedAsync(variant)).ShouldBe(5);
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Reservations WHERE IDUser = {customer.User} AND Status = N'Active'")).ShouldBe(1);
    }

    private static void Refused(ApiWriteResponse reply, HttpStatusCode status, string code, string message)
    {
        reply.Status.ShouldBe(status);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
        reply.Body["error"]!["message"]!.GetValue<string>().ShouldBe(message);
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    private Task<ApiWriteResponse> StartAsync(int user, string role = "Customer") =>
        ApiClient.SendAsync(database, HttpMethod.Post, Path, TestTokens.Sign(role, Text(user)), null, $"prueba-res-{Guid.NewGuid():N}");

    private Task<int> UserAsync() => IdAsync($"""
        INSERT dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente{++_users}@reserva.test', N'x', N'Cliente de la reserva');
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private async Task<(int User, int Cart)> CustomerAsync(params (int Variant, int Quantity)[] lines)
    {
        var user = await UserAsync();
        var cart = await IdAsync($"INSERT dbo.Carts (IDUser, Status) VALUES ({user}, N'Active'); SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;");
        foreach (var (variant, quantity) in lines)
        {
            await database.ExecuteAsync($"INSERT dbo.CartItems (IDCart, IDVariant, Quantity) VALUES ({cart}, {variant}, {quantity});");
        }

        return (user, cart);
    }

    private Task<int> VariantAsync(int stock)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        return IdAsync($"""
            INSERT dbo.Products (IDCategory, Name) VALUES ({_category}, N'Prueba reserva {suffix}');
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'PRUEBARES-{suffix}', 10.00, {stock});
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
    }

    // Una variante suelta y su paquete de seis, que sale de la misma existencia
    private async Task<(int Unit, int Pack)> PackedVariantAsync(int stock)
    {
        var unit = await VariantAsync(stock);
        var pack = await IdAsync($"""
            INSERT dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant)
            SELECT IDProduct, CONCAT(SKU, N'-6'), 50.00, 6, IDVariant FROM dbo.Variants WHERE IDVariant = {unit};
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        return (unit, pack);
    }

    // La reserva de una persona sin lo que la distingue de la de otra: estado, duración y líneas
    private async Task<string> SnapshotAsync(int user)
    {
        var rows = await database.QueryAsync($"""
            SELECT Line = CONCAT(Status, N' ', DATEDIFF(SECOND, CreatedAt, ExpiresAt), N' ', IDOrder) FROM dbo.Reservations WHERE IDUser = {user}
            UNION ALL SELECT CONCAT(N'line ', rl.IDVariant, N' ', rl.Quantity) FROM dbo.ReservationLines AS rl
                      JOIN dbo.Reservations AS r ON r.IDReservation = rl.IDReservation WHERE r.IDUser = {user}
            """);
        return string.Join('\n', rows.Select(row => (string)row["Line"]!).Order(StringComparer.Ordinal));
    }

    private Task<int> ReservedAsync(int variant) => IdAsync($"SELECT ReservedStock AS Id FROM dbo.Variants WHERE IDVariant = {variant}");

    private async Task<int> IdAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private Task SetMinutesAsync(string? minutes) => database.ExecuteAsync(minutes is null
        ? "DELETE FROM dbo.Configuration WHERE SettingKey = N'ReservationMinutes'"
        : $"""
            UPDATE dbo.Configuration SET SettingValue = N'{minutes}' WHERE SettingKey = N'ReservationMinutes';
            IF @@ROWCOUNT = 0 INSERT dbo.Configuration (SettingKey, SettingValue) VALUES (N'ReservationMinutes', N'{minutes}');
            """);
}
