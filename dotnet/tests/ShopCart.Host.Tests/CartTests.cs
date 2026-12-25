// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Ver el carrito y aplicarle o quitarle un cupón. El carrito que se lee es el que daba <c>SP_Cart_Get</c> (que la base de pruebas
/// conserva como referencia), con los importes calculados en C#; aplicar y quitar el cupón responden como los procedimientos que reemplazan.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class CartTests(ShopCartDatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/api/v1/cart";
    private const string Visitor = "7c9e6679-7425-40de-944b-e07fc1f90ae7";

    // Lo que crean estas pruebas se llama PRUEBACAR, "Prueba carrito" o termina en @carrito.test
    private const string Cleanup = $$"""
        DECLARE @coupons TABLE (IDCoupon INT PRIMARY KEY);
        INSERT @coupons SELECT IDCoupon FROM dbo.Coupons WHERE Code LIKE N'PRUEBACAR%';
        DELETE FROM dbo.CouponUsages WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Orders WHERE OrderNumber LIKE N'PRUEBACAR-%';
        UPDATE dbo.Carts SET IDCoupon = NULL WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE GuestToken = '{{Visitor}}'
            OR IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@carrito.test'));
        DELETE FROM dbo.Carts WHERE GuestToken = '{{Visitor}}'
            OR IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@carrito.test');
        DELETE FROM dbo.Coupons WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBACAR%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba carrito%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba carrito%';
        DELETE FROM dbo.Users WHERE Email LIKE N'%@carrito.test';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-car-%';
        """;

    private int _customer;
    private int _other;
    private int _category;
    private int _cake;
    private int _cookie;
    private string? _vatBefore;

    private string Token => TestTokens.Sign(subject: _customer.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        _vatBefore = (await database.QueryAsync("SELECT SettingValue AS V FROM dbo.Configuration WHERE SettingKey = N'VatRate'")).SingleOrDefault()?["V"] as string;
        await database.ExecuteAsync("""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente@carrito.test', N'x', N'Cliente del carrito');
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'otra@carrito.test', N'x', N'Otra del carrito');
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba carrito pasteles');
            """);
        _customer = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@carrito.test'");
        _other = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'otra@carrito.test'");
        _category = await IdAsync("SELECT IDCategory AS Id FROM dbo.Categories WHERE Name = N'Prueba carrito pasteles'");
        _cake = await NewVariantAsync("PRUEBACAR-TORTA", 125.50m, 50);
        _cookie = await NewVariantAsync("PRUEBACAR-GALLETA", 7.35m, 50);
    }

    public async ValueTask DisposeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync(_vatBefore is null
            ? "DELETE FROM dbo.Configuration WHERE SettingKey = N'VatRate'"
            : $"UPDATE dbo.Configuration SET SettingValue = N'{_vatBefore}' WHERE SettingKey = N'VatRate'");
    }

    private async Task<int> IdAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private Task<int> NewVariantAsync(string sku, decimal price, int stock) => IdAsync($"""
        INSERT INTO dbo.Products (IDCategory, Name) VALUES ({_category}, N'Prueba carrito {sku}');
        INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'{sku}', {price.ToString(CultureInfo.InvariantCulture)}, {stock});
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private async Task<int> CartOfAsync(int user) => await IdAsync($"""
        INSERT INTO dbo.Carts (IDUser, Status) VALUES ({user}, N'Active');
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private Task AddLineAsync(int cart, int variant, int quantity, string? inscription = null) => database.ExecuteAsync($"""
        INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity, Inscription)
        VALUES ({cart}, {variant}, {quantity}, {(inscription is null ? "NULL" : $"N'{inscription}'")});
        """);

    private Task<int> NewCouponAsync(string code, string type = "Percentage", string value = "10.00", string minimum = "0.00", string window = "'2020-01-01', '2099-12-31'", string extra = "") => IdAsync($"""
        INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt) VALUES (N'{code}', N'{type}', {value}, {minimum}, {window});
        DECLARE @id INT = SCOPE_IDENTITY();
        {extra}
        SELECT @id AS Id;
        """);

    /// <summary>Lo que daría Express: el carrito de <c>SP_Cart_Get</c> con las claves y las líneas como las sirve la API.</summary>
    private async Task<JsonNode> ExpectedAsync(string identity)
    {
        var rows = await database.QueryAsync($"EXEC dbo.SP_Cart_Get {identity}");
        return Oracle.Row(rows[0], "Lines");
    }

    private async Task AssertSameCartAsync(string identity, string? token, string? visitor = null)
    {
        var reply = await GetAsync(token, visitor);
        reply.Status.ShouldBe(HttpStatusCode.OK);
        var expected = await ExpectedAsync(identity);
        Oracle.SameJson(reply.Body, expected).ShouldBeTrue($"API: {reply.Body}\nSQL: {expected}");
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    private static async Task<ApiWriteResponse> SendAsync(ShopCartDatabaseFixture database, HttpMethod method, string path, string? token, string? json, string? key, string? visitor)
    {
        using var client = database.CreateClient();
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");
        }

        if (visitor is not null)
        {
            request.Headers.TryAddWithoutValidation("X-Cart-Token", visitor);
        }

        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new ApiWriteResponse(response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), response.Headers.Contains("Idempotent-Replayed"), null);
    }

    private Task<ApiWriteResponse> GetAsync(string? token, string? visitor = null) =>
        SendAsync(database, HttpMethod.Get, Path, token, null, null, visitor);

    private Task<ApiWriteResponse> ApplyAsync(string code, string? token = null) =>
        SendAsync(database, HttpMethod.Post, $"{Path}/coupon", token ?? Token, new JsonObject { ["code"] = code }.ToJsonString(), $"prueba-car-{Guid.NewGuid():N}", null);

    private Task<ApiWriteResponse> RemoveAsync(string? token = null) =>
        SendAsync(database, HttpMethod.Delete, $"{Path}/coupon", token ?? Token, null, null, null);

    private static void ShouldFailWith(ApiWriteResponse reply, HttpStatusCode status, string code)
    {
        reply.Status.ShouldBe(status);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
    }

    [Fact]
    public async Task Who_has_no_token_and_no_account_gets_an_empty_cart()
    {
        var reply = await GetAsync(null);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["idCart"].ShouldBeNull();
        reply.Body["total"]!.GetValue<string>().ShouldBe("0.00");
        reply.Body["lines"]!.AsArray().ShouldBeEmpty();
        OpenApiContract.Load().Check("GET", Path, 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_account_without_a_cart_gets_the_same_empty_cart_as_the_procedure()
    {
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);
    }

    [Fact]
    public async Task An_account_cart_matches_the_procedure_line_by_line_and_cent_by_cent()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cake, 3, "Feliz cumpleaños");
        await AddLineAsync(cart, _cookie, 7);

        await AssertSameCartAsync($"@IDUser = {_customer}", Token);
    }

    [Fact]
    public async Task A_visitor_cart_is_found_by_its_token_and_the_account_wins_when_both_come()
    {
        await database.ExecuteAsync($"INSERT INTO dbo.Carts (GuestToken, Status) VALUES ('{Visitor}', N'Active')");
        var visitorCart = await IdAsync($"SELECT IDCart AS Id FROM dbo.Carts WHERE GuestToken = '{Visitor}'");
        await AddLineAsync(visitorCart, _cookie, 2);

        await AssertSameCartAsync($"@GuestToken = '{Visitor}'", null, Visitor);

        var accountCart = await CartOfAsync(_customer);
        await AddLineAsync(accountCart, _cake, 1);
        var both = await GetAsync(Token, Visitor);
        both.Body!["idCart"]!.GetValue<int>().ShouldBe(accountCart);
    }

    [Fact]
    public async Task A_malformed_visitor_token_or_an_invalid_bearer_is_refused_instead_of_treated_as_a_visitor()
    {
        ShouldFailWith(await GetAsync(null, "no-es-un-uuid"), HttpStatusCode.BadRequest, "CART_TOKEN_INVALID");
        ShouldFailWith(await GetAsync("token.roto.aqui"), HttpStatusCode.Unauthorized, "TOKEN_INVALID");
    }

    [Fact]
    public async Task Lines_that_cannot_be_bought_and_coupon_reasons_match_the_procedure()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cake, 2);
        await AddLineAsync(cart, _cookie, 5);
        var coupon = await NewCouponAsync("PRUEBACAR-MIN", minimum: "5000.00");
        await database.ExecuteAsync($"UPDATE dbo.Carts SET IDCoupon = {coupon} WHERE IDCart = {cart}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Coupons SET MinimumAmount = 0, IsActive = 0 WHERE IDCoupon = {coupon}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Coupons SET IsActive = 1, EndsAt = '2021-01-01' WHERE IDCoupon = {coupon}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Coupons SET EndsAt = '2099-12-31' WHERE IDCoupon = {coupon}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Coupons SET TotalUsageLimit = 5, UsageCount = 5 WHERE IDCoupon = {coupon}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Variants SET OnHandStock = 3 WHERE IDVariant = {_cookie}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);

        await database.ExecuteAsync($"UPDATE dbo.Variants SET IsActive = 0 WHERE IDVariant = {_cake}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);
    }

    [Fact]
    public async Task The_vat_rate_comes_from_the_configuration_and_a_rate_out_of_range_shows_zero()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cake, 3);
        foreach (var rate in new[] { "0", "12", "7", "100", "abc", "150" })
        {
            await database.ExecuteAsync($"""
                IF EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'VatRate') UPDATE dbo.Configuration SET SettingValue = N'{rate}' WHERE SettingKey = N'VatRate';
                ELSE INSERT INTO dbo.Configuration (SettingKey, SettingValue) VALUES (N'VatRate', N'{rate}');
                """);
            var reply = await GetAsync(Token);
            reply.Status.ShouldBe(HttpStatusCode.OK, rate);
            if (rate != "150")
            {
                Oracle.SameJson(reply.Body, await ExpectedAsync($"@IDUser = {_customer}")).ShouldBeTrue($"IVA {rate}: {reply.Body}");
            }
            else
            {
                reply.Body!["vat"]!.GetValue<string>().ShouldBe("0.00");
                reply.Body["taxableBase"]!.GetValue<string>().ShouldBe("0.00");
            }
        }
    }

    [Fact]
    public async Task Applying_a_coupon_sets_it_on_the_cart_and_answers_the_cart_the_procedure_would_show()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cake, 2);
        await NewCouponAsync("PRUEBACAR-10", value: "10.00");

        var reply = await ApplyAsync("  pruebacar-10 ");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["couponCode"]!.GetValue<string>().ShouldBe("PRUEBACAR-10");
        reply.Body["couponReason"]!.GetValue<string>().ShouldBe("Valid");
        reply.Body["discount"]!.GetValue<string>().ShouldBe("25.10");
        Oracle.SameJson(reply.Body, await ExpectedAsync($"@IDUser = {_customer}")).ShouldBeTrue();
        OpenApiContract.Load().Check("POST", $"{Path}/coupon", 200, reply.Body).ShouldBeEmpty();
        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Carts WHERE IDCart = {cart} AND IDCoupon IS NOT NULL AND LastActivityAt >= DATEADD(MINUTE, -5, SYSUTCDATETIME())")).ShouldBe(1);
    }

    [Fact]
    public async Task A_second_coupon_replaces_the_first_and_removing_it_clears_the_cart_and_can_be_repeated()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cake, 2);
        await NewCouponAsync("PRUEBACAR-A", value: "10.00");
        await NewCouponAsync("PRUEBACAR-B", type: "FixedAmount", value: "20.00");

        (await ApplyAsync("PRUEBACAR-A")).Status.ShouldBe(HttpStatusCode.OK);
        var second = await ApplyAsync("PRUEBACAR-B");
        second.Body!["couponCode"]!.GetValue<string>().ShouldBe("PRUEBACAR-B");
        second.Body["discount"]!.GetValue<string>().ShouldBe("20.00");

        var removed = await RemoveAsync();
        var again = await RemoveAsync();

        removed.Status.ShouldBe(HttpStatusCode.OK);
        removed.Body!["couponCode"].ShouldBeNull();
        removed.Body["discount"]!.GetValue<string>().ShouldBe("0.00");
        again.Status.ShouldBe(HttpStatusCode.OK);
        Oracle.SameJson(again.Body, await ExpectedAsync($"@IDUser = {_customer}")).ShouldBeTrue();
        OpenApiContract.Load().Check("DELETE", $"{Path}/coupon", 200, removed.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Removing_a_coupon_without_a_cart_answers_the_empty_cart()
    {
        var reply = await RemoveAsync();

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["idCart"].ShouldBeNull();
    }

    [Fact]
    public async Task A_coupon_is_refused_with_the_code_and_status_of_each_reason()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cookie, 1);
        await NewCouponAsync("PRUEBACAR-MIN", minimum: "5000.00");
        await NewCouponAsync("PRUEBACAR-OLD", window: "'2020-01-01', '2020-12-31'");
        await NewCouponAsync("PRUEBACAR-LATE", window: "'2098-01-01', '2099-12-31'");
        var off = await NewCouponAsync("PRUEBACAR-OFF");
        await database.ExecuteAsync($"UPDATE dbo.Coupons SET IsActive = 0 WHERE IDCoupon = {off}");
        await NewCouponAsync("PRUEBACAR-FULL", extra: "UPDATE dbo.Coupons SET TotalUsageLimit = 1 WHERE IDCoupon = @id; UPDATE dbo.Coupons SET UsageCount = 1 WHERE IDCoupon = @id;");
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba carrito otra');
            DECLARE @other INT = SCOPE_IDENTITY();
            INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, IDCategory)
            VALUES (N'PRUEBACAR-CAT', N'Percentage', 10, 0, '2020-01-01', '2099-12-31', @other);
            """);

        var rejections = new Dictionary<string, (HttpStatusCode Status, string Code)>
        {
            ["PRUEBACAR-NOPE"] = (HttpStatusCode.NotFound, "COUPON_NOT_FOUND"),
            ["PRUEBACAR-MIN"] = (HttpStatusCode.UnprocessableEntity, "COUPON_MINIMUM_NOT_MET"),
            ["PRUEBACAR-OLD"] = (HttpStatusCode.UnprocessableEntity, "COUPON_EXPIRED"),
            ["PRUEBACAR-LATE"] = (HttpStatusCode.UnprocessableEntity, "COUPON_NOT_STARTED"),
            ["PRUEBACAR-OFF"] = (HttpStatusCode.UnprocessableEntity, "COUPON_INACTIVE"),
            ["PRUEBACAR-FULL"] = (HttpStatusCode.Conflict, "COUPON_EXHAUSTED"),
            ["PRUEBACAR-CAT"] = (HttpStatusCode.UnprocessableEntity, "COUPON_NOT_APPLICABLE"),
        };
        foreach (var (code, expected) in rejections)
        {
            ShouldFailWith(await ApplyAsync(code), expected.Status, expected.Code);
        }

        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Carts WHERE IDCart = {cart} AND IDCoupon IS NULL")).ShouldBe(1);
    }

    [Fact]
    public async Task A_coupon_the_person_already_used_is_refused_even_from_another_account_with_the_same_email_key()
    {
        var cart = await CartOfAsync(_customer);
        await AddLineAsync(cart, _cookie, 1);
        var coupon = await NewCouponAsync("PRUEBACAR-ONCE", extra: "UPDATE dbo.Coupons SET PerCustomerUsageLimit = 1 WHERE IDCoupon = @id;");
        // La misma persona con otra cuenta: la etiqueta +alias no cambia su clave de correo
        await database.ExecuteAsync($"UPDATE dbo.Users SET Email = N'cliente+alias@carrito.test' WHERE IDUser = {_other}");
        var order = await IdAsync($"""
            INSERT INTO dbo.Orders (OrderNumber, IDUser, IDOrderStatus, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, FulfilmentType,
                                    DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment)
            VALUES (N'PRUEBACAR-1', {_other}, 1, CAST(SYSUTCDATETIME() AS DATE), 112, 0, 0, 112, 100, 12, N'Delivery',
                    N'Otra', N'55550000', N'1a calle', N'Guatemala', N'Guatemala');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        await database.ExecuteAsync($"INSERT INTO dbo.CouponUsages (IDCoupon, IDUser, IDOrder, DiscountAmount) VALUES ({coupon}, {_other}, {order}, 1.00)");

        var reply = await ApplyAsync("PRUEBACAR-ONCE");

        ShouldFailWith(reply, HttpStatusCode.UnprocessableEntity, "COUPON_ALREADY_USED");
        // Y si ya estaba puesto en el carrito, la lectura deja de descontarlo y dice por qué
        await database.ExecuteAsync($"UPDATE dbo.Carts SET IDCoupon = {coupon} WHERE IDCart = {cart}");
        await AssertSameCartAsync($"@IDUser = {_customer}", Token);
        await database.ExecuteAsync("DELETE FROM dbo.CouponUsages WHERE IDOrder IN (SELECT IDOrder FROM dbo.Orders WHERE OrderNumber = N'PRUEBACAR-1'); DELETE FROM dbo.Orders WHERE OrderNumber = N'PRUEBACAR-1';");
    }

    [Fact]
    public async Task Applying_needs_an_account_a_cart_with_lines_and_a_registered_customer()
    {
        await NewCouponAsync("PRUEBACAR-10");

        ShouldFailWith(await ApplyAsync("PRUEBACAR-10"), HttpStatusCode.NotFound, "NOT_FOUND");

        var cart = await CartOfAsync(_customer);
        ShouldFailWith(await ApplyAsync("PRUEBACAR-10"), HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION");

        await database.ExecuteAsync($"UPDATE dbo.Users SET IsGuest = 1 WHERE IDUser = {_customer}");
        await AddLineAsync(cart, _cookie, 1);
        ShouldFailWith(await ApplyAsync("PRUEBACAR-10"), HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED");
    }

    [Fact]
    public async Task Applying_a_coupon_never_touches_the_cart_of_another_customer()
    {
        var mine = await CartOfAsync(_customer);
        var theirs = await CartOfAsync(_other);
        await AddLineAsync(mine, _cake, 1);
        await AddLineAsync(theirs, _cake, 1);
        await NewCouponAsync("PRUEBACAR-10");

        (await ApplyAsync("PRUEBACAR-10")).Status.ShouldBe(HttpStatusCode.OK);

        (await IdAsync($"SELECT COUNT(*) AS Id FROM dbo.Carts WHERE IDCart = {theirs} AND IDCoupon IS NULL")).ShouldBe(1);
    }

    [Fact]
    public async Task The_coupon_routes_validate_the_body_the_token_and_the_idempotency_key()
    {
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/coupon", null, "{\"code\":\"X\"}", "prueba-car-1", null), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/coupon", Token, "{\"code\":\"X\"}", null, null), HttpStatusCode.BadRequest, "IDEMPOTENCY_KEY_REQUIRED");
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/coupon", Token, "{\"code\":\"  \"}", "prueba-car-2", null), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/coupon", Token, "{roto", "prueba-car-3", null), HttpStatusCode.BadRequest, "INVALID_JSON");
        ShouldFailWith(await SendAsync(database, HttpMethod.Delete, $"{Path}/coupon", null, null, null, null), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task Each_visitor_counts_its_own_requests_by_token_and_is_limited_after_sixty_a_minute()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        async Task<HttpStatusCode> AskAsync(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Path);
            request.Headers.TryAddWithoutValidation("X-Cart-Token", token);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            return response.StatusCode;
        }

        for (var i = 0; i < 60; i++)
        {
            (await AskAsync(Visitor)).ShouldBe(HttpStatusCode.OK);
        }

        (await AskAsync(Visitor)).ShouldBe(HttpStatusCode.TooManyRequests);
        (await AskAsync("0b6f1c2a-3d4e-4f50-8a9b-1c2d3e4f5a6b")).ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("SELECT IDCart, IDUser, GuestToken, IDCoupon, LastActivityAt FROM dbo.Carts")]
    [InlineData("SELECT IDCartItem, IDVariant, Quantity, Inscription FROM dbo.CartItems")]
    [InlineData("SELECT IDUser, EmailKey FROM dbo.VW_User_EmailKeys")]
    [InlineData("SELECT IDUser, IsVoided FROM dbo.CouponUsages")]
    [InlineData("UPDATE dbo.Carts SET IDCoupon = NULL, LastActivityAt = SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("UPDATE dbo.Carts SET IDUser = NULL, GuestToken = NULL, Status = N'Active' WHERE 1 = 0")]
    [InlineData("INSERT dbo.Carts (IDUser, Status) SELECT 1, N'Active' WHERE 1 = 0")]
    [InlineData("UPDATE dbo.CartItems SET Quantity = 1, Inscription = NULL WHERE 1 = 0")]
    [InlineData("INSERT dbo.CartItems (IDCart, IDVariant, Quantity) SELECT 1, 1, 1 WHERE 1 = 0")]
    [InlineData("DELETE FROM dbo.CartItems WHERE 1 = 0")]
    [InlineData("SELECT IDReservation, IDCart, Status FROM dbo.Reservations")]
    [InlineData("SELECT IDReservation, IDVariant, Quantity FROM dbo.ReservationLines")]
    [InlineData("SELECT IDUser, ExpiresAt FROM dbo.Reservations")]
    // Liberar una reserva es cambiar su estado
    [InlineData("UPDATE dbo.Reservations SET Status = N'Released' WHERE 1 = 0")]
    // La llave guardada es un resumen: el pedido la lee para reconocer una confirmación repetida
    [InlineData("SELECT IdempotencyKey, ExpiresAt FROM dbo.Payments")]
    public async Task The_application_account_reads_and_changes_only_what_the_cart_needs(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("UPDATE dbo.CartItems SET IDCart = 1")]
    [InlineData("UPDATE dbo.Carts SET CreatedAt = SYSUTCDATETIME()")]
    [InlineData("SELECT CreatedAt FROM dbo.Reservations")]
    [InlineData("DELETE FROM dbo.Reservations")]
    [InlineData("UPDATE dbo.Reservations SET CreatedAt = SYSUTCDATETIME()")]
    [InlineData("SELECT EmailKey FROM dbo.Users")]
    public async Task The_application_account_cannot_move_a_line_between_carts_nor_delete_a_reservation_nor_read_the_email_key_of_the_table(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
