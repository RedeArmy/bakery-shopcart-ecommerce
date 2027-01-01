// Textos y datos en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary><c>/api/v1/admin/shop-settings</c> (TD-47): quién cambia qué, con qué límites y qué deja en la bitácora.</summary>
[Trait("Category", "Database")]
public sealed class ShopSettingsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/shop-settings";

    private int _administrator;

    private string Token => TestTokens.Sign(subject: _administrator.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'admin@ajustes.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
              VALUES (3, N'admin@ajustes.test', N'x', N'Admin de ajustes'), (2, N'operador@ajustes.test', N'x', N'Operador de ajustes');
            """);
        _administrator = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'admin@ajustes.test'"))[0]["IDUser"]!;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static JsonObject Body(string shipping = "30.00", int attempts = 4) => new()
    {
        ["shippingCost"] = shipping,
        ["freeShippingFrom"] = "400.00",
        ["reservationMinutes"] = 20,
        ["depositReservationHours"] = 48,
        ["minDepositHours"] = 3,
        ["rejectionGraceHours"] = 6,
        ["maxDepositAttempts"] = attempts,
        ["maxDeliveryDaysAhead"] = 90,
        ["maxOpenCashOrders"] = 1,
    };

    private Task<ApiWriteResponse> PutAsync(JsonObject body, string? token = null) =>
        ApiClient.SendAsync(database, HttpMethod.Put, Path, token ?? Token, body.ToJsonString());

    [Fact]
    public async Task An_administrator_changes_them_and_the_change_is_audited()
    {
        var reply = await PutAsync(Body());

        reply.Status.ShouldBe(HttpStatusCode.OK);
        reply.Body!["shippingCost"]!.GetValue<string>().ShouldBe("30.00");
        OpenApiContract.Load().Check("PUT", Path, 200, reply.Body).ShouldBeEmpty();
        var stored = await database.QueryAsync("SELECT SettingValue FROM dbo.Configuration WHERE SettingKey = N'ShippingCost'");
        stored[0]["SettingValue"].ShouldBe("30.00");
        var read = await ApiClient.GetAsync(database, Path, Token);
        read.Body!["maxDepositAttempts"]!.GetValue<int>().ShouldBe(4);
        var audit = await database.QueryAsync("SELECT TOP (1) NewValue, IDUser FROM dbo.AuditLog WHERE EntityName = N'ShopSettings' ORDER BY IDAuditLog DESC");
        audit[0]["IDUser"].ShouldBe(_administrator);
        ((string)audit[0]["NewValue"]!).ShouldContain("\"ShippingCost\":\"30.00\"");
    }

    [Theory]
    [InlineData("10000.01", 3)]
    [InlineData("1.5", 3)]
    [InlineData("25.00", 11)]
    public async Task A_value_outside_the_limits_changes_nothing(string shipping, int attempts)
    {
        var before = await database.QueryAsync("SELECT SettingValue FROM dbo.Configuration WHERE SettingKey = N'ShippingCost'");

        var reply = await PutAsync(Body(shipping, attempts));

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        var after = await database.QueryAsync("SELECT SettingValue FROM dbo.Configuration WHERE SettingKey = N'ShippingCost'");
        after[0]["SettingValue"].ShouldBe(before[0]["SettingValue"]);
    }

    [Fact]
    public async Task Nobody_else_can_read_or_change_them()
    {
        (await ApiClient.GetAsync(database, Path)).Status.ShouldBe(HttpStatusCode.Unauthorized);
        var operatorId = (int)(await database.QueryAsync("SELECT IDUser FROM dbo.Users WHERE Email = N'operador@ajustes.test'"))[0]["IDUser"]!;
        var operatorToken = TestTokens.Sign(subject: operatorId.ToString(System.Globalization.CultureInfo.InvariantCulture), role: "Operator");
        (await PutAsync(Body(), operatorToken)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("UPDATE dbo.Configuration SET SettingValue = N'0' WHERE SettingKey = N'VatRate'")]
    [InlineData("UPDATE dbo.VW_ShopSettings SET SettingKey = N'VatRate' WHERE SettingKey = N'ShippingCost'")]
    public async Task The_application_account_cannot_reach_the_other_settings(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull();
}
