// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Cambiar las líneas del carrito y fusionar el del visitante. Lo que hace .NET se compara con los procedimientos que reemplaza
/// (<c>SP_Cart_SetItemQuantity</c>, <c>SP_Cart_RemoveItem</c> y <c>SP_Cart_MergeGuest</c>, en <c>ReferenceProcedures</c>): dos cuentas con el mismo
/// carrito, una cambiada por la API y otra por el procedimiento, tienen que acabar con las mismas líneas.
/// </summary>
[Trait("Category", "Database")]
public sealed class CartLinesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/cart";
    private const string Visitor = "5b1c7e1a-93a4-4c1f-8f0e-2d6a9b7c3e41";
    private const string OtherVisitor = "c3d8f2a6-1b47-4e9d-a5f0-7e2b6c9d1a38";

    // Lo que crean estas pruebas se llama PRUEBALIN, "Prueba lineas" o termina en @lineas.test
    private const string Cleanup = $$"""
        DECLARE @carts TABLE (IDCart INT PRIMARY KEY);
        INSERT @carts SELECT IDCart FROM dbo.Carts
          WHERE GuestToken IN ('{{Visitor}}', '{{OtherVisitor}}') OR IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@lineas.test');
        UPDATE v SET ReservedStock = 0 FROM dbo.Variants AS v WHERE v.SKU LIKE N'PRUEBALIN%';
        DELETE FROM dbo.ReservationLines WHERE IDReservation IN (SELECT IDReservation FROM dbo.Reservations WHERE IDCart IN (SELECT IDCart FROM @carts));
        DELETE FROM dbo.Reservations WHERE IDCart IN (SELECT IDCart FROM @carts);
        DELETE FROM dbo.Orders WHERE OrderNumber LIKE N'PRUEBALIN%';
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM @carts);
        DELETE FROM dbo.Carts WHERE IDCart IN (SELECT IDCart FROM @carts);
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBALIN%' AND IDStockVariant IS NOT NULL;
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBALIN%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba lineas%';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Prueba lineas%';
        DELETE FROM dbo.Users WHERE Email LIKE N'%@lineas.test';
        DELETE FROM dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'prueba-lin-%';
        """;

    private int _customer;
    private int _twin;
    private int _category;
    private int _cake;
    private int _cookie;
    private int _cupcake;

    private string Token => TestTokens.Sign(subject: _customer.ToString(CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync("""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente@lineas.test', N'x', N'Cliente de las lineas');
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'gemela@lineas.test', N'x', N'Gemela de las lineas');
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba lineas pasteles');
            """);
        _customer = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@lineas.test'");
        _twin = await IdAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'gemela@lineas.test'");
        _category = await IdAsync("SELECT IDCategory AS Id FROM dbo.Categories WHERE Name = N'Prueba lineas pasteles'");
        _cake = await NewVariantAsync("PRUEBALIN-TORTA", 125.50m, 10);
        _cookie = await NewVariantAsync("PRUEBALIN-GALLETA", 7.35m, 10);
        _cupcake = await NewVariantAsync("PRUEBALIN-MAGDALENA", 4.00m, 10);
    }

    public async ValueTask DisposeAsync() => await database.ExecuteAsync(Cleanup);

    private async Task<int> IdAsync(string query) => (int)(await database.QueryAsync(query))[0]["Id"]!;

    private Task<int> NewVariantAsync(string sku, decimal price, int stock, int leadTimeDays = 0) => IdAsync($"""
        INSERT INTO dbo.Products (IDCategory, Name, LeadTimeDays) VALUES ({_category}, N'Prueba lineas {sku}', {leadTimeDays});
        INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'{sku}', {price.ToString(CultureInfo.InvariantCulture)}, {stock});
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private Task<int> CartOfAsync(int? user, string? token = null) => IdAsync($"""
        INSERT INTO dbo.Carts (IDUser, GuestToken, Status) VALUES ({(user is null ? "NULL" : user.Value.ToString(CultureInfo.InvariantCulture))}, {(token is null ? "NULL" : $"'{token}'")}, N'Active');
        SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
        """);

    private Task AddLineAsync(int cart, int variant, int quantity, string? inscription = null) => database.ExecuteAsync($"""
        INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity, Inscription)
        VALUES ({cart}, {variant}, {quantity}, {(inscription is null ? "NULL" : $"N'{inscription}'")});
        """);

    /// <summary>Una reserva activa de un carrito sobre una variante: aparta las unidades como lo hace el cobro.</summary>
    private Task ReserveAsync(int cart, int user, int variant, int quantity) => database.ExecuteAsync($"""
        INSERT INTO dbo.Reservations (IDCart, IDUser, Status, ExpiresAt) VALUES ({cart}, {user}, N'Active', DATEADD(HOUR, 1, SYSUTCDATETIME()));
        INSERT INTO dbo.ReservationLines (IDReservation, IDVariant, Quantity) VALUES (SCOPE_IDENTITY(), {variant}, {quantity});
        UPDATE dbo.Variants SET ReservedStock = ReservedStock + {quantity} WHERE IDVariant = {variant};
        """);

    private async Task AddAsVisitorAsync(string token, params (int Variant, int Quantity, string? Inscription)[] lines)
    {
        var cart = await CartOfAsync(null, token);
        foreach (var (variant, quantity, inscription) in lines)
        {
            await AddLineAsync(cart, variant, quantity, inscription);
        }
    }

    /// <summary>Las líneas del carrito activo de una cuenta, en un texto que se puede comparar.</summary>
    private async Task<string> LinesOfAsync(int user) => string.Join(";", (await database.QueryAsync($"""
        SELECT CONCAT(ci.IDVariant, ':', ci.Quantity, ':', ISNULL(ci.Inscription, N'-')) AS Line
        FROM dbo.CartItems AS ci JOIN dbo.Carts AS c ON c.IDCart = ci.IDCart
        WHERE c.IDUser = {user} AND c.Status = N'Active' ORDER BY ci.IDVariant
        """)).Select(row => (string)row["Line"]!));

    private async Task<string> LinesOfVisitorAsync(string token) => string.Join(";", (await database.QueryAsync($"""
        SELECT CONCAT(ci.IDVariant, ':', ci.Quantity, ':', ISNULL(ci.Inscription, N'-')) AS Line
        FROM dbo.CartItems AS ci JOIN dbo.Carts AS c ON c.IDCart = ci.IDCart
        WHERE c.GuestToken = '{token}' AND c.Status = N'Active' ORDER BY ci.IDVariant
        """)).Select(row => (string)row["Line"]!));

    private async Task<string> StatusOfVisitorAsync(string token) =>
        (string)(await database.QueryAsync($"SELECT Status AS S FROM dbo.Carts WHERE GuestToken = '{token}'")).Single()["S"]!;

    private async Task<int> CountAsync(string query) => (int)(await database.QueryAsync(query))[0]["N"]!;

    private static async Task<ApiWriteResponse> SendAsync(ShopCartDatabaseFixture database, HttpMethod method, string path, string? token, string? json, string? visitor, string? key = null, bool withKey = true)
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

        if (method != HttpMethod.Get && withKey)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key ?? $"prueba-lin-{Guid.NewGuid():N}");
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return new ApiWriteResponse(response.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text), response.Headers.Contains("Idempotent-Replayed"), null);
    }

    /// <summary>Pone la cantidad como cuenta (con el token de <see cref="Token"/>) o, si se da <paramref name="visitor"/>, como visitante.</summary>
    private Task<ApiWriteResponse> SetAsync(int variant, JsonNode? quantity, string? token = null, string? visitor = null, string? inscription = null)
    {
        var body = new JsonObject { ["quantity"] = quantity };
        if (inscription is not null)
        {
            body["inscription"] = inscription;
        }

        return SendAsync(database, HttpMethod.Put, $"{Path}/items/{variant}", visitor is null ? token ?? Token : token, body.ToJsonString(), visitor);
    }

    private Task<ApiWriteResponse> SetAsync(int variant, int quantity, string? token = null, string? visitor = null, string? inscription = null) =>
        SetAsync(variant, JsonValue.Create(quantity), token, visitor, inscription);

    private Task<ApiWriteResponse> RemoveAsync(int variant) =>
        SendAsync(database, HttpMethod.Delete, $"{Path}/items/{variant}", Token, null, null);

    private Task<ApiWriteResponse> MergeAsync(string guestToken, string? token = null) =>
        SendAsync(database, HttpMethod.Post, $"{Path}/merge", token ?? Token, new JsonObject { ["guestToken"] = guestToken }.ToJsonString(), null);

    private static void ShouldFailWith(ApiWriteResponse reply, HttpStatusCode status, string code)
    {
        reply.Status.ShouldBe(status);
        reply.Body!["error"]!["code"]!.GetValue<string>().ShouldBe(code);
    }

    [Fact]
    public async Task Setting_a_quantity_creates_the_cart_and_the_line_and_answers_with_the_priced_cart()
    {
        var reply = await SetAsync(_cake, 2, inscription: "  Feliz cumpleaños  ");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["total"]!.GetValue<string>().ShouldBe("251.00");
        reply.Body["itemCount"]!.GetValue<int>().ShouldBe(2);
        reply.Body["lines"]![0]!["inscription"]!.GetValue<string>().ShouldBe("Feliz cumpleaños");
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:2:Feliz cumpleaños");
        OpenApiContract.Load().Check("PUT", $"{Path}/items/{{variantId}}", 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_quantity_is_absolute_so_repeating_a_request_changes_nothing_and_lowering_works()
    {
        (await SetAsync(_cake, 3)).Status.ShouldBe(HttpStatusCode.OK);
        (await SetAsync(_cake, 3)).Status.ShouldBe(HttpStatusCode.OK);
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:3:-");

        (await SetAsync(_cake, 1)).Status.ShouldBe(HttpStatusCode.OK);
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:1:-");
    }

    [Fact]
    public async Task A_visitor_cart_is_kept_apart_by_its_token_and_a_blank_inscription_is_not_stored()
    {
        (await SetAsync(_cookie, 1, token: null, visitor: Visitor, inscription: "   ")).Status.ShouldBe(HttpStatusCode.OK);
        (await SetAsync(_cookie, 5, token: null, visitor: OtherVisitor)).Status.ShouldBe(HttpStatusCode.OK);

        (await LinesOfVisitorAsync(Visitor)).ShouldBe($"{_cookie}:1:-");
        (await LinesOfVisitorAsync(OtherVisitor)).ShouldBe($"{_cookie}:5:-");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("100")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("\"2\"")]
    [InlineData("null")]
    public async Task A_quantity_outside_1_to_99_or_not_a_whole_number_is_refused(string quantity)
    {
        var reply = await SetAsync(_cake, JsonNode.Parse(quantity));

        ShouldFailWith(reply, HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Carts WHERE IDUser = {_customer}")).ShouldBe(0);
    }

    [Fact]
    public async Task A_long_inscription_a_bad_variant_id_and_a_bad_body_are_refused()
    {
        ShouldFailWith(await SetAsync(_cake, 1, inscription: new string('x', 61)), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/0", Token, """{"quantity":1}""", null), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/abc", Token, """{"quantity":1}""", null), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cake}", Token, "{no", null), HttpStatusCode.BadRequest, "INVALID_JSON");
    }

    [Fact]
    public async Task A_request_with_no_account_and_no_token_or_with_a_bad_one_is_refused()
    {
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cake}", null, """{"quantity":1}""", null, withKey: false), HttpStatusCode.BadRequest, "CART_TOKEN_REQUIRED");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cake}", null, """{"quantity":1}""", null), HttpStatusCode.BadRequest, "IDEMPOTENCY_SCOPE_MISSING");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cake}", null, """{"quantity":1}""", "no-es-un-uuid"), HttpStatusCode.BadRequest, "CART_TOKEN_INVALID");
        ShouldFailWith(await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cake}", "bearer-invalido", """{"quantity":1}""", null), HttpStatusCode.Unauthorized, "TOKEN_INVALID");
        ShouldFailWith(await SendAsync(database, HttpMethod.Delete, $"{Path}/items/{_cake}", null, null, null, withKey: false), HttpStatusCode.BadRequest, "CART_TOKEN_REQUIRED");
    }

    [Fact]
    public async Task A_visitor_repeating_an_idempotency_key_gets_the_same_answer_and_the_same_cart()
    {
        const string key = "prueba-lin-repetida-1";
        var first = await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cookie}", null, """{"quantity":2}""", Visitor, key);
        var second = await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cookie}", null, """{"quantity":2}""", Visitor, key);
        var other = await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cookie}", null, """{"quantity":2}""", OtherVisitor, key);

        first.Status.ShouldBe(HttpStatusCode.OK);
        second.Replayed.ShouldBeTrue();
        second.Body!.ToJsonString().ShouldBe(first.Body!.ToJsonString());
        // La llave es de quien la usa: otro visitante con la misma llave no la reproduce
        other.Replayed.ShouldBeFalse();
        (await LinesOfVisitorAsync(OtherVisitor)).ShouldBe($"{_cookie}:2:-");
    }

    [Fact]
    public async Task Two_accounts_using_the_same_idempotency_key_never_see_each_others_answer()
    {
        // La llave se arma al correr: ningún literal con forma de secreto entra en el repositorio
        var key = $"prueba-lin-{Guid.NewGuid():N}";
        var twinToken = TestTokens.Sign(subject: _twin.ToString(CultureInfo.InvariantCulture));

        var mine = await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cookie}", Token, """{"quantity":2}""", null, key);
        var theirs = await SendAsync(database, HttpMethod.Put, $"{Path}/items/{_cookie}", twinToken, """{"quantity":5}""", null, key);

        mine.Status.ShouldBe(HttpStatusCode.OK);
        theirs.Status.ShouldBe(HttpStatusCode.OK);
        theirs.Replayed.ShouldBeFalse();
        (await LinesOfAsync(_customer)).ShouldBe($"{_cookie}:2:-");
        (await LinesOfAsync(_twin)).ShouldBe($"{_cookie}:5:-");
    }

    [Fact]
    public async Task More_than_the_stock_is_refused_with_the_units_left_and_exactly_the_stock_is_accepted()
    {
        var above = await SetAsync(_cake, 11);
        ShouldFailWith(above, HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");
        above.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Only 10 units are available.");
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Carts WHERE IDUser = {_customer}")).ShouldBe(0);

        (await SetAsync(_cake, 4)).Status.ShouldBe(HttpStatusCode.OK);
        ShouldFailWith(await SetAsync(_cake, 40), HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:4:-");
        (await SetAsync(_cake, 10)).Status.ShouldBe(HttpStatusCode.OK);
        ShouldFailWith(await SetAsync(_cookie, 11, token: null, visitor: Visitor), HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");
    }

    [Fact]
    public async Task Units_reserved_by_another_customer_are_not_available_but_the_own_reservation_counts()
    {
        var otherCart = await CartOfAsync(_twin);
        await AddLineAsync(otherCart, _cake, 4);
        await ReserveAsync(otherCart, _twin, _cake, 4);

        (await SetAsync(_cake, 6)).Status.ShouldBe(HttpStatusCode.OK);
        var seven = await SetAsync(_cake, 7);
        ShouldFailWith(seven, HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");
        seven.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Only 6 units are available.");

        // El cliente reserva lo que queda y puede repetir la misma cantidad: lo suyo ya apartado cuenta como disponible
        var cart = await IdAsync($"SELECT IDCart AS Id FROM dbo.Carts WHERE IDUser = {_customer}");
        await ReserveAsync(cart, _customer, _cake, 6);
        (await SetAsync(_cake, 6)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Packs_that_share_one_stock_count_in_packs_rounded_down()
    {
        var bag = await IdAsync($"""
            INSERT INTO dbo.Products (IDCategory, Name) VALUES ({_category}, N'Prueba lineas champurradas');
            DECLARE @product INT = SCOPE_IDENTITY();
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock, UnitsPerPack) VALUES (@product, N'PRUEBALIN-UNIDAD', 3.00, 50, 1);
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant) VALUES (@product, N'PRUEBALIN-BOLSA6', 15.00, 6, SCOPE_IDENTITY());
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);

        // 50 unidades son 8 bolsas de 6 y sobran 2
        var nine = await SetAsync(bag, 9);
        ShouldFailWith(nine, HttpStatusCode.Conflict, "INSUFFICIENT_STOCK");
        nine.Body!["error"]!["message"]!.GetValue<string>().ShouldBe("Only 8 units are available.");
        (await SetAsync(bag, 8)).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_unknown_variant_is_not_found_and_an_inactive_one_cannot_be_added()
    {
        ShouldFailWith(await SetAsync(2_000_000_000, 1), HttpStatusCode.NotFound, "NOT_FOUND");

        await database.ExecuteAsync($"UPDATE dbo.Variants SET IsActive = 0 WHERE IDVariant = {_cookie}");
        ShouldFailWith(await SetAsync(_cookie, 1), HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION");
        await database.ExecuteAsync($"UPDATE dbo.Variants SET IsActive = 1 WHERE IDVariant = {_cookie}; UPDATE p SET IsActive = 0 FROM dbo.Products AS p JOIN dbo.Variants AS v ON v.IDProduct = p.IDProduct WHERE v.IDVariant = {_cookie}");
        ShouldFailWith(await SetAsync(_cookie, 1), HttpStatusCode.UnprocessableEntity, "BUSINESS_RULE_VIOLATION");
    }

    [Fact]
    public async Task A_visitor_and_a_guest_account_cannot_personalise_or_order_made_to_order_products_but_an_account_can()
    {
        var custom = await NewVariantAsync("PRUEBALIN-ENCARGO", 300.00m, 10, leadTimeDays: 2);
        var guest = await IdAsync("""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest) VALUES (1, N'invitado@lineas.test', N'!', N'Invitado', 1);
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        var guestToken = TestTokens.Sign(subject: guest.ToString(CultureInfo.InvariantCulture));

        ShouldFailWith(await SetAsync(_cookie, 1, token: null, visitor: Visitor, inscription: "Feliz"), HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED");
        ShouldFailWith(await SetAsync(custom, 1, token: null, visitor: Visitor), HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED");
        ShouldFailWith(await SetAsync(_cookie, 1, token: guestToken, inscription: "Feliz"), HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED");
        ShouldFailWith(await SetAsync(custom, 1, token: guestToken), HttpStatusCode.UnprocessableEntity, "ACCOUNT_REQUIRED");

        // Un producto del mismo día sí lo piden
        (await SetAsync(_cookie, 3, token: null, visitor: Visitor)).Status.ShouldBe(HttpStatusCode.OK);
        (await SetAsync(_cookie, 3, token: guestToken)).Status.ShouldBe(HttpStatusCode.OK);

        (await SetAsync(custom, 1, inscription: "Feliz")).Status.ShouldBe(HttpStatusCode.OK);
        (await LinesOfAsync(_customer)).ShouldBe($"{custom}:1:Feliz");
    }

    [Fact]
    public async Task Changing_or_removing_a_line_releases_the_active_reservation_of_an_account()
    {
        (await SetAsync(_cake, 2)).Status.ShouldBe(HttpStatusCode.OK);
        var cart = await IdAsync($"SELECT IDCart AS Id FROM dbo.Carts WHERE IDUser = {_customer}");
        await ReserveAsync(cart, _customer, _cake, 2);

        (await SetAsync(_cake, 3)).Status.ShouldBe(HttpStatusCode.OK);
        (await database.QueryAsync($"SELECT Status AS S FROM dbo.Reservations WHERE IDCart = {cart}")).Single()["S"].ShouldBe("Released");
        (await database.QueryAsync($"SELECT ReservedStock AS R FROM dbo.Variants WHERE IDVariant = {_cake}"))[0]["R"].ShouldBe(0);

        await ReserveAsync(cart, _customer, _cake, 3);
        (await RemoveAsync(_cake)).Status.ShouldBe(HttpStatusCode.OK);
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Reservations WHERE IDCart = {cart} AND Status = N'Active'")).ShouldBe(0);
        (await database.QueryAsync($"SELECT ReservedStock AS R FROM dbo.Variants WHERE IDVariant = {_cake}"))[0]["R"].ShouldBe(0);
    }

    [Fact]
    public async Task A_release_returns_the_units_once_and_leaves_the_reservation_of_an_order()
    {
        (await SetAsync(_cake, 2)).Status.ShouldBe(HttpStatusCode.OK);
        var cart = await IdAsync($"SELECT IDCart AS Id FROM dbo.Carts WHERE IDUser = {_customer}");

        // La reserva ligada a un pedido la conserva el pedido: cambiar el carrito no devuelve sus unidades
        await ReserveAsync(cart, _customer, _cake, 3);
        var order = await IdAsync($"""
            INSERT INTO dbo.Orders (OrderNumber, IDUser, IDOrderStatus, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat, FulfilmentType,
                                    DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment)
            VALUES (N'PRUEBALIN-1', {_customer}, 1, CAST(SYSUTCDATETIME() AS DATE), 112, 0, 0, 112, 100, 12, N'Delivery',
                    N'Cliente', N'55550000', N'1a calle', N'Guatemala', N'Guatemala');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
        await database.ExecuteAsync($"UPDATE dbo.Reservations SET IDOrder = {order} WHERE IDCart = {cart};");
        (await SetAsync(_cake, 1)).Status.ShouldBe(HttpStatusCode.OK);
        (await CountAsync($"SELECT ReservedStock AS N FROM dbo.Variants WHERE IDVariant = {_cake}")).ShouldBe(3);
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Reservations WHERE IDCart = {cart} AND Status = N'Active'")).ShouldBe(1);

        // Sin pedido se libera, y un segundo cambio no devuelve las unidades otra vez
        await database.ExecuteAsync($"UPDATE dbo.Reservations SET IDOrder = NULL WHERE IDCart = {cart};");
        (await SetAsync(_cake, 2)).Status.ShouldBe(HttpStatusCode.OK);
        (await SetAsync(_cake, 1)).Status.ShouldBe(HttpStatusCode.OK);
        (await CountAsync($"SELECT ReservedStock AS N FROM dbo.Variants WHERE IDVariant = {_cake}")).ShouldBe(0);
    }

    [Fact]
    public async Task Removing_a_line_is_harmless_when_repeated_or_when_there_is_no_cart_and_never_touches_another_cart()
    {
        var empty = await RemoveAsync(_cake);
        empty.Status.ShouldBe(HttpStatusCode.OK);
        empty.Body!["idCart"].ShouldBeNull();

        (await SetAsync(_cake, 1)).Status.ShouldBe(HttpStatusCode.OK);
        (await SetAsync(_cookie, 1)).Status.ShouldBe(HttpStatusCode.OK);
        var twinCart = await CartOfAsync(_twin);
        await AddLineAsync(twinCart, _cake, 1);

        (await RemoveAsync(_cake)).Status.ShouldBe(HttpStatusCode.OK);
        (await RemoveAsync(_cake)).Status.ShouldBe(HttpStatusCode.OK);

        (await LinesOfAsync(_customer)).ShouldBe($"{_cookie}:1:-");
        (await LinesOfAsync(_twin)).ShouldBe($"{_cake}:1:-");
    }

    [Fact]
    public async Task A_line_set_through_the_api_matches_the_procedure_on_a_twin_account()
    {
        await database.ExecuteAsync($"""
            DECLARE @cart INT;
            EXEC dbo.SP_Cart_SetItemQuantity @IDUser = {_twin}, @IDVariant = {_cake}, @Quantity = 3, @Inscription = N' Hola ', @IDCart = @cart OUTPUT;
            EXEC dbo.SP_Cart_SetItemQuantity @IDUser = {_twin}, @IDVariant = {_cookie}, @Quantity = 2, @IDCart = @cart OUTPUT;
            EXEC dbo.SP_Cart_SetItemQuantity @IDUser = {_twin}, @IDVariant = {_cookie}, @Quantity = 5, @IDCart = @cart OUTPUT;
            EXEC dbo.SP_Cart_RemoveItem @IDUser = {_twin}, @IDVariant = {_cake};
            EXEC dbo.SP_Cart_SetItemQuantity @IDUser = {_twin}, @IDVariant = {_cake}, @Quantity = 1, @IDCart = @cart OUTPUT;
            """);
        await SetAsync(_cake, 3, inscription: " Hola ");
        await SetAsync(_cookie, 2);
        await SetAsync(_cookie, 5);
        await RemoveAsync(_cake);
        await SetAsync(_cake, 1);

        (await LinesOfAsync(_customer)).ShouldBe(await LinesOfAsync(_twin));
    }

    [Fact]
    public async Task A_visitor_cart_becomes_the_cart_of_a_customer_who_had_none_adjusted_to_the_stock()
    {
        await AddAsVisitorAsync(Visitor, (_cake, 3, "Para ti"), (_cookie, 8, null), (_cupcake, 2, null));
        await AddAsVisitorAsync(OtherVisitor, (_cake, 3, "Para ti"), (_cookie, 8, null), (_cupcake, 2, null));
        await database.ExecuteAsync($"UPDATE dbo.Variants SET OnHandStock = 4 WHERE IDVariant = {_cookie}; UPDATE dbo.Variants SET OnHandStock = 0 WHERE IDVariant = {_cupcake}");
        await database.ExecuteAsync($"EXEC dbo.SP_Cart_MergeGuest @IDUser = {_twin}, @GuestToken = '{OtherVisitor}'");

        var reply = await MergeAsync(Visitor);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("POST", $"{Path}/merge", 200, reply.Body).ShouldBeEmpty();
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:3:Para ti;{_cookie}:4:-");
        (await LinesOfAsync(_customer)).ShouldBe(await LinesOfAsync(_twin));
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Carts WHERE GuestToken = '{Visitor}'")).ShouldBe(0);
    }

    [Fact]
    public async Task Merging_two_carts_adds_with_the_caps_keeps_the_customer_inscription_and_discards_the_visitor_cart()
    {
        await database.ExecuteAsync($"UPDATE dbo.Variants SET OnHandStock = 99 WHERE IDVariant = {_cake}; UPDATE dbo.Variants SET OnHandStock = 3 WHERE IDVariant = {_cookie}");
        foreach (var (user, token) in new[] { (_customer, Visitor), (_twin, OtherVisitor) })
        {
            var customerCart = await CartOfAsync(user);
            await AddLineAsync(customerCart, _cake, 90, "Mia");
            await AddLineAsync(customerCart, _cookie, 2);
            await AddAsVisitorAsync(token, (_cake, 20, "Suya"), (_cookie, 2, null), (_cupcake, 4, "Ajena"));
        }

        await database.ExecuteAsync($"EXEC dbo.SP_Cart_MergeGuest @IDUser = {_twin}, @GuestToken = '{OtherVisitor}'");
        (await MergeAsync(Visitor)).Status.ShouldBe(HttpStatusCode.OK);

        (await LinesOfAsync(_customer)).ShouldBe(await LinesOfAsync(_twin));
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:99:Mia;{_cookie}:3:-;{_cupcake}:4:Ajena");
        (await StatusOfVisitorAsync(Visitor)).ShouldBe("Discarded");
        (await LinesOfVisitorAsync(Visitor)).ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Merging_never_lowers_a_quantity_the_customer_had_and_leaves_out_what_sold_out()
    {
        foreach (var (user, token) in new[] { (_customer, Visitor), (_twin, OtherVisitor) })
        {
            var customerCart = await CartOfAsync(user);
            await AddLineAsync(customerCart, _cake, 8);
            await AddAsVisitorAsync(token, (_cake, 2, null), (_cookie, 6, null), (_cupcake, 2, null));
        }

        await database.ExecuteAsync($"UPDATE dbo.Variants SET OnHandStock = 5 WHERE IDVariant = {_cake}; UPDATE dbo.Variants SET OnHandStock = 4 WHERE IDVariant = {_cookie}; UPDATE dbo.Variants SET OnHandStock = 0 WHERE IDVariant = {_cupcake}");
        await database.ExecuteAsync($"EXEC dbo.SP_Cart_MergeGuest @IDUser = {_twin}, @GuestToken = '{OtherVisitor}'");
        (await MergeAsync(Visitor)).Status.ShouldBe(HttpStatusCode.OK);

        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:8:-;{_cookie}:4:-");
        (await LinesOfAsync(_customer)).ShouldBe(await LinesOfAsync(_twin));
    }

    [Fact]
    public async Task Merging_releases_the_reservation_of_the_customer_cart_and_twice_changes_nothing()
    {
        var customerCart = await CartOfAsync(_customer);
        await AddLineAsync(customerCart, _cake, 1);
        await ReserveAsync(customerCart, _customer, _cake, 1);
        await AddAsVisitorAsync(Visitor, (_cake, 2, null));

        (await MergeAsync(Visitor)).Status.ShouldBe(HttpStatusCode.OK);
        var first = await LinesOfAsync(_customer);
        (await MergeAsync(Visitor)).Status.ShouldBe(HttpStatusCode.OK);

        first.ShouldBe($"{_cake}:3:-");
        (await LinesOfAsync(_customer)).ShouldBe(first);
        (await CountAsync($"SELECT COUNT(*) AS N FROM dbo.Reservations WHERE IDCart = {customerCart} AND Status = N'Active'")).ShouldBe(0);
    }

    [Fact]
    public async Task Merging_with_no_visitor_cart_keeps_the_cart_of_the_customer_and_answers_with_it()
    {
        var customerCart = await CartOfAsync(_customer);
        await AddLineAsync(customerCart, _cake, 1);

        var reply = await MergeAsync("0e9f1a2b-3c4d-4e5f-8a6b-7c8d9e0f1a2b");

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["idCart"]!.GetValue<int>().ShouldBe(customerCart);
        (await LinesOfAsync(_customer)).ShouldBe($"{_cake}:1:-");
    }

    [Fact]
    public async Task The_merge_needs_an_account_and_a_visitor_token_that_is_a_uuid()
    {
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/merge", null, $$"""{"guestToken":"{{Visitor}}"}""", null), HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        ShouldFailWith(await MergeAsync("no-es-un-uuid"), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
        ShouldFailWith(await SendAsync(database, HttpMethod.Post, $"{Path}/merge", Token, "{}", null), HttpStatusCode.BadRequest, "VALIDATION_ERROR");
    }
}
