// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La copia de los datos propios y el borrado de la cuenta (TD-49).</summary>
[Trait("Category", "Database")]
public sealed class PersonalDataTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string DataPath = "/api/v1/account/data";
    private const string ErasurePath = "/api/v1/account/erasure";
    private const string Password = "clave-larga-de-prueba-1";

    [Fact]
    public async Task The_copy_has_the_profile_and_the_addresses_of_the_caller_only()
    {
        var (_, email, token) = await CustomerAsync();
        await CustomerAsync();

        var reply = await ApiClient.SendAsync(database, HttpMethod.Get, DataPath, token);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("GET", DataPath, 200, reply.Body).ShouldBeEmpty();
        reply.Body!["profile"]!["email"]!.GetValue<string>().ShouldBe(email);
        reply.Body["addresses"]!.AsArray().ShouldHaveSingleItem()!["line1"]!.GetValue<string>().ShouldBe("1a calle 2-3");
        reply.Body["orders"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Erasing_needs_the_password_then_leaves_nothing_of_the_person()
    {
        var (user, email, token) = await CustomerAsync();

        var wrong = await EraseAsync(token, "otra-clave-larga");
        var erased = await EraseAsync(token, Password);

        wrong.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        erased.Status.ShouldBe(HttpStatusCode.NoContent);
        var row = (await database.QueryAsync($"SELECT * FROM dbo.Users WHERE IDUser = {user}")).ShouldHaveSingleItem();
        row["Email"].ShouldBe($"erased-{user}@erased.invalid");
        row["FullName"].ShouldBe("Cuenta eliminada");
        row["Phone"].ShouldBeNull();
        row["IsActive"].ShouldBe(false);
        (await database.QueryAsync($"SELECT * FROM dbo.Addresses WHERE IDUser = {user}"))
            .ShouldHaveSingleItem()["Line1"].ShouldBe("-");
        // El token que ya tenía no sirve para escribir ni para volver a leer los datos, y el correo queda libre
        (await EraseAsync(token, Password)).Status.ShouldBe(HttpStatusCode.Unauthorized);
        (await ApiClient.SendAsync(database, HttpMethod.Get, DataPath, token)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await RegisterAsync(email)).Status.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_open_order_keeps_the_account_and_the_copy_includes_it()
    {
        var (user, _, token) = await CustomerAsync();
        await database.ExecuteAsync($"""
            INSERT dbo.Categories (Name) VALUES (N'Datos {user}');
            INSERT dbo.Products (IDCategory, Name) VALUES (SCOPE_IDENTITY(), N'Datos {user}');
            INSERT dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'DATOS-{user}', 100, 10);
            DECLARE @Variant INT = SCOPE_IDENTITY();
            INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality,
                DeliveryDepartment, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat)
            VALUES (N'DATOS-{user}', {user}, 1, N'Ana', N'55550000', N'1a calle', N'Guatemala', N'Guatemala', '2027-02-01', 100, 0, 0, 100, 89.29, 10.71);
            INSERT dbo.OrderLines (IDOrder, IDVariant, IDCategory, SKU, ProductName, Attributes, Quantity, UnitPrice, LineTotal, Inscription)
            SELECT SCOPE_IDENTITY(), @Variant, IDCategory, N'DATOS-{user}', N'Pastel', N'', 1, 100, 100, N'Feliz día'
            FROM dbo.Products WHERE IDProduct = (SELECT IDProduct FROM dbo.Variants WHERE IDVariant = @Variant);
            """);

        try
        {
            var copy = await ApiClient.SendAsync(database, HttpMethod.Get, DataPath, token);
            var refused = await EraseAsync(token, Password);

            OpenApiContract.Load().Check("GET", DataPath, 200, copy.Body).ShouldBeEmpty();
            var order = copy.Body!["orders"]!.AsArray().ShouldHaveSingleItem()!;
            order["total"]!.GetValue<string>().ShouldBe("100.00");
            order["lines"]!.AsArray().ShouldHaveSingleItem()!["inscription"]!.GetValue<string>().ShouldBe("Feliz día");
            refused.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
            refused.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("ACCOUNT_HAS_OPEN_ORDERS");
            (await database.QueryAsync($"SELECT IsActive FROM dbo.Users WHERE IDUser = {user}"))[0]["IsActive"].ShouldBe(true);
        }
        finally
        {
            await database.ExecuteAsync($"""
                DELETE FROM dbo.OrderLines WHERE SKU = N'DATOS-{user}';
                DELETE FROM dbo.Orders WHERE OrderNumber = N'DATOS-{user}';
                DELETE FROM dbo.Variants WHERE SKU = N'DATOS-{user}';
                DELETE FROM dbo.Products WHERE Name = N'Datos {user}';
                DELETE FROM dbo.Categories WHERE Name = N'Datos {user}';
                """);
        }
    }

    [Theory]
    [InlineData("UPDATE dbo.VW_Customer_Erasure SET Email = N'intruso@robo.test' WHERE IDUser = {0}")]
    [InlineData("UPDATE dbo.VW_Customer_Erasure SET Phone = N'11111111' WHERE IDUser = {0}")]
    [InlineData("UPDATE dbo.VW_Customer_Erasure SET FullName = N'Otra persona' WHERE IDUser = {0}")]
    [InlineData("UPDATE dbo.Users SET Email = N'intruso@robo.test' WHERE IDUser = {0}")]
    [InlineData("DELETE FROM dbo.VW_Customer_Erasure WHERE IDUser = {0}")]
    public async Task The_application_account_cannot_change_the_contact_of_a_customer(string statement)
    {
        var (user, email, _) = await CustomerAsync();

        var error = await database.AsApplicationAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture, statement, user));

        error.ShouldNotBeNull();
        (await database.QueryAsync($"SELECT Email FROM dbo.Users WHERE IDUser = {user}"))[0]["Email"].ShouldBe(email);
    }

    private Task<ApiWriteResponse> EraseAsync(string token, string password) =>
        ApiClient.SendAsync(database, HttpMethod.Post, ErasurePath, token, new JsonObject { ["password"] = password }.ToJsonString());

    private Task<ApiWriteResponse> RegisterAsync(string email) => ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/register",
        json: new JsonObject { ["email"] = email, ["password"] = Password, ["fullName"] = "Ana López", ["phone"] = "55550000", ["termsVersion"] = ShopCart.SharedKernel.Policies.Version }.ToJsonString());

    private async Task<(int User, string Email, string Token)> CustomerAsync()
    {
        var email = $"datos-{Guid.NewGuid():N}@personales.test";
        var user = (await RegisterAsync(email)).Body!["idUser"]!.GetValue<int>();
        await database.ExecuteAsync($"""
            INSERT dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
            VALUES ({user}, N'Casa', N'Ana', N'55550000', N'1a calle 2-3', N'Guatemala', N'Guatemala')
            """);
        var session = await ApiClient.SendAsync(database, HttpMethod.Post, "/api/v1/auth/login",
            json: new JsonObject { ["email"] = email, ["password"] = Password }.ToJsonString());
        return (user, email, session.Body!["accessToken"]!.GetValue<string>());
    }
}
