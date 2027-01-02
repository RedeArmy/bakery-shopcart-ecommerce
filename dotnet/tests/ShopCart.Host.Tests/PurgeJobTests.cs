using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Cart.Infrastructure;
using ShopCart.Host.Infrastructure;
using ShopCart.Identity.Infrastructure;
using ShopCart.Payments.Infrastructure;
using ShopCart.PersistenceKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La purga de datos (antes <c>SP_Jobs_PurgeExpired</c>), ejecutada con la cadena de conexión del Host.</summary>
[Trait("Category", "Database")]
public sealed class PurgeJobTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    // cspell:disable
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    // La base es compartida: lo que estas pruebas crean y la purga no borra se quita, o las del catálogo no podrían vaciarlo
    public async ValueTask DisposeAsync() => await database.ExecuteAsync("""
        DECLARE @Users TABLE (Id INT);
        INSERT INTO @Users SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@purge.test';
        DECLARE @Variants TABLE (Id INT);
        INSERT INTO @Variants SELECT v.IDVariant FROM dbo.Variants AS v JOIN dbo.Products AS p ON p.IDProduct = v.IDProduct WHERE p.Name LIKE N'Purge %';
        DECLARE @Carts TABLE (Id INT);
        INSERT INTO @Carts SELECT DISTINCT IDCart FROM dbo.CartItems WHERE IDVariant IN (SELECT Id FROM @Variants);
        DELETE FROM dbo.ReservationLines WHERE IDVariant IN (SELECT Id FROM @Variants);
        DELETE FROM dbo.Reservations WHERE IDCart IN (SELECT Id FROM @Carts);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT Id FROM @Carts);
        DELETE FROM dbo.Carts WHERE IDCart IN (SELECT Id FROM @Carts);
        DELETE FROM dbo.Variants WHERE IDVariant IN (SELECT Id FROM @Variants);
        DELETE FROM dbo.Products WHERE Name LIKE N'Purge %';
        DELETE FROM dbo.Categories WHERE Name LIKE N'Purge %';
        DELETE FROM dbo.RefreshTokens WHERE IDUser IN (SELECT Id FROM @Users);
        DELETE FROM dbo.Addresses WHERE IDUser IN (SELECT Id FROM @Users);
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT Id FROM @Users);
        DELETE FROM dbo.Users WHERE IDUser IN (SELECT Id FROM @Users);
        DELETE FROM dbo.ReceivedWebhooks WHERE EventType = N'purge-test';
        DELETE FROM dbo.IdempotentRequests WHERE Route = N'/purge';
        """);

    [Fact]
    public async Task A_family_of_refresh_tokens_goes_whole_and_in_an_order_the_foreign_key_accepts()
    {
        var user = await AccountAsync();
        var (old, mixed, recent) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var first = await TokenAsync(user, old, daysAgo: 60);
        var second = await TokenAsync(user, old, daysAgo: 55);
        var third = await TokenAsync(user, old, daysAgo: 50);
        await database.ExecuteAsync(
            $"UPDATE dbo.RefreshTokens SET IDReplacedBy = {second} WHERE IDRefreshToken = {first}; " +
            $"UPDATE dbo.RefreshTokens SET IDReplacedBy = {third} WHERE IDRefreshToken = {second};");
        await TokenAsync(user, mixed, daysAgo: 300);
        await TokenAsync(user, mixed, daysAgo: -5);
        await TokenAsync(user, recent, daysAgo: 5);
        using var host = new DatabaseApiFactory(database.ConnectionString);

        // Lotes de uno: la cadena se reparte en tres
        await host.Services.GetRequiredService<RefreshTokenPurge>()
            .RunAsync(new PurgeBatches(1, 50), TestContext.Current.CancellationToken);

        (await CountAsync($"dbo.RefreshTokens WHERE IDFamily = '{old}'")).ShouldBe(0);
        (await CountAsync($"dbo.RefreshTokens WHERE IDFamily = '{mixed}'")).ShouldBe(2);
        (await CountAsync($"dbo.RefreshTokens WHERE IDFamily = '{recent}'")).ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_guests_that_never_bought_and_cannot_return_are_removed()
    {
        var idle = await GuestAsync(daysAgo: 60);
        var returning = await GuestAsync(daysAgo: 60);
        var recent = await GuestAsync(daysAgo: 5);
        var registered = await AccountAsync();
        await database.ExecuteAsync($"UPDATE dbo.Users SET CreatedAt = DATEADD(DAY, -400, SYSUTCDATETIME()) WHERE IDUser = {registered}");
        await TokenAsync(idle, Guid.NewGuid(), daysAgo: 40);
        await TokenAsync(returning, Guid.NewGuid(), daysAgo: -5);
        await database.ExecuteAsync($"""
            INSERT dbo.Addresses (IDUser, Label, Recipient, Phone, Line1, Municipality, Department)
            VALUES ({idle}, N'Casa', N'Ana', N'55550000', N'1a calle', N'Guatemala', N'Guatemala');
            INSERT dbo.Carts (IDUser, Status, LastActivityAt) VALUES ({idle}, N'Active', DATEADD(DAY, -50, SYSUTCDATETIME()));
            INSERT dbo.Reservations (IDUser, IDCart, Status, ExpiresAt)
            VALUES ({idle}, SCOPE_IDENTITY(), N'Released', DATEADD(DAY, -45, SYSUTCDATETIME()));
            """);
        using var host = new DatabaseApiFactory(database.ConnectionString);

        await host.Services.GetRequiredService<GuestAccountPurge>()
            .RunAsync(new PurgeBatches(1, 50), TestContext.Current.CancellationToken);

        (await CountAsync($"dbo.Users WHERE IDUser = {idle}")).ShouldBe(0);
        (await CountAsync($"dbo.Users WHERE IDUser IN ({returning}, {recent}, {registered})")).ShouldBe(3);
    }

    [Fact]
    public async Task Old_webhooks_go_in_batches_up_to_the_limit_and_the_next_run_continues()
    {
        var mark = Guid.NewGuid().ToString("N");
        using var host = new DatabaseApiFactory(database.ConnectionString);
        var job = host.Services.GetRequiredService<WebhookPurge>();
        await job.RunAsync(TestContext.Current.CancellationToken);
        for (var index = 0; index < 5; index++)
        {
            await WebhookAsync($"{mark}-old{index}", daysAgo: 100);
        }

        await WebhookAsync($"{mark}-recent", daysAgo: 80);
        var limited = new PurgeBatches(2, 2);

        await job.RunAsync(limited, TestContext.Current.CancellationToken);
        (await CountAsync($"dbo.ReceivedWebhooks WHERE MessageId LIKE N'{mark}%'")).ShouldBe(2);
        await job.RunAsync(limited, TestContext.Current.CancellationToken);
        (await CountAsync($"dbo.ReceivedWebhooks WHERE MessageId = N'{mark}-recent'")).ShouldBe(1);
        (await CountAsync($"dbo.ReceivedWebhooks WHERE MessageId LIKE N'{mark}%'")).ShouldBe(1);
    }

    [Theory]
    [InlineData("7", 0)]
    [InlineData("abc", 1)]
    [InlineData("0", 1)]
    public async Task The_period_comes_from_the_configuration_and_an_unusable_value_uses_the_default(string configured, int left)
    {
        var mark = Guid.NewGuid().ToString("N");
        await WebhookAsync(mark, daysAgo: 12);
        using var host = new DatabaseApiFactory(database.ConnectionString);
        await database.ExecuteAsync($"UPDATE dbo.Configuration SET SettingValue = N'{configured}' WHERE SettingKey = N'RetentionWebhookDays'");
        try
        {
            await host.Services.GetRequiredService<WebhookPurge>().RunAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            await database.ExecuteAsync("UPDATE dbo.Configuration SET SettingValue = N'90' WHERE SettingKey = N'RetentionWebhookDays'");
        }

        (await CountAsync($"dbo.ReceivedWebhooks WHERE MessageId = N'{mark}'")).ShouldBe(left);
    }

    [Fact]
    public async Task Only_idle_guest_carts_and_old_reservations_without_an_order_are_deleted()
    {
        var user = await AccountAsync();
        var variant = await VariantAsync();
        var idle = await CartAsync(user: null, daysAgo: 40, variant);
        var active = await CartAsync(user: null, daysAgo: 1, variant);
        var owned = await CartAsync(user, daysAgo: 400, variant);
        var old = await ReservationAsync(owned, user, "Released", daysAgo: 120, variant);
        var recent = await ReservationAsync(owned, user, "Expired", daysAgo: 10, variant);
        using var host = new DatabaseApiFactory(database.ConnectionString);

        await host.Services.GetRequiredService<CartRetentionPurge>().RunAsync(TestContext.Current.CancellationToken);

        (await CountAsync($"dbo.Carts WHERE IDCart = {idle}")).ShouldBe(0);
        (await CountAsync($"dbo.CartItems WHERE IDCart = {idle}")).ShouldBe(0);
        (await CountAsync($"dbo.CartItems WHERE IDCart IN ({active}, {owned})")).ShouldBe(2);
        (await CountAsync($"dbo.Reservations WHERE IDReservation = {old}")).ShouldBe(0);
        (await CountAsync($"dbo.ReservationLines WHERE IDReservation = {old}")).ShouldBe(0);
        (await CountAsync($"dbo.Reservations WHERE IDReservation = {recent}")).ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_expired_idempotency_keys_are_deleted()
    {
        var mark = Guid.NewGuid().ToString("N");
        await KeyAsync($"{mark}-old", expiresInHours: -1);
        await KeyAsync($"{mark}-new", expiresInHours: 1);
        using var host = new DatabaseApiFactory(database.ConnectionString);
        using var measurements = new Measurements("shopcart.purge.deleted", "data", "idempotency_keys");

        await host.Services.GetRequiredService<IdempotencyPurge>().RunAsync(TestContext.Current.CancellationToken);

        (await CountAsync($"dbo.IdempotentRequests WHERE IdempotencyKey = N'{mark}-old'")).ShouldBe(0);
        (await CountAsync($"dbo.IdempotentRequests WHERE IdempotencyKey = N'{mark}-new'")).ShouldBe(1);
        measurements.Total.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Theory]
    [InlineData("dbo.IdempotentRequests")]
    [InlineData("dbo.RefreshTokens")]
    [InlineData("dbo.ReceivedWebhooks")]
    [InlineData("dbo.Carts")]
    [InlineData("dbo.Reservations")]
    [InlineData("dbo.ReservationLines")]
    public async Task The_application_account_cannot_delete_from_the_tables_the_purge_cleans(string table) =>
        (await database.AsApplicationAsync($"DELETE FROM {table} WHERE 1 = 0")).ShouldNotBeNull().ShouldContain("denied");

    [Fact]
    public async Task Through_the_views_the_application_account_deletes_only_what_has_expired()
    {
        var mark = Guid.NewGuid().ToString("N");
        var user = await AccountAsync();
        var variant = await VariantAsync();
        var (idle, active, owned) = (
            await CartAsync(user: null, daysAgo: 40, variant), await CartAsync(user: null, daysAgo: 1, variant), await CartAsync(user, daysAgo: 400, variant));
        var (old, recent) = (await ReservationAsync(owned, user, "Released", daysAgo: 120, variant), await ReservationAsync(owned, user, "Expired", daysAgo: 10, variant));
        var (deadFamily, liveFamily) = (Guid.NewGuid(), Guid.NewGuid());
        await TokenAsync(user, deadFamily, daysAgo: 60);
        await TokenAsync(user, liveFamily, daysAgo: -5);
        await WebhookAsync($"{mark}-old", daysAgo: 100);
        await WebhookAsync($"{mark}-new", daysAgo: 1);
        await KeyAsync($"{mark}-old", expiresInHours: -1);
        await KeyAsync($"{mark}-new", expiresInHours: 1);

        // Borrados sin ningún filtro: lo que sobrevive lo protege la vista, no la consulta
        foreach (var view in (string[])["ReservationLines", "Reservations", "RefreshTokens", "ReceivedWebhooks", "IdempotentRequests"])
        {
            (await database.AsApplicationAsync($"DELETE FROM dbo.VW_Purge_{view}")).ShouldBeNull();
        }

        (await database.AsApplicationAsync($"DELETE FROM dbo.CartItems WHERE IDCart = {idle}; DELETE FROM dbo.VW_Purge_Carts")).ShouldBeNull();

        (await CountAsync($"dbo.Carts WHERE IDCart IN ({idle}, {active}, {owned})")).ShouldBe(2);
        (await CountAsync($"dbo.Reservations WHERE IDReservation IN ({old}, {recent})")).ShouldBe(1);
        (await CountAsync($"dbo.ReservationLines WHERE IDReservation = {recent}")).ShouldBe(1);
        (await CountAsync($"dbo.RefreshTokens WHERE IDFamily IN ('{deadFamily}', '{liveFamily}')")).ShouldBe(1);
        (await CountAsync($"dbo.ReceivedWebhooks WHERE MessageId LIKE N'{mark}%'")).ShouldBe(1);
        (await CountAsync($"dbo.IdempotentRequests WHERE IdempotencyKey LIKE N'{mark}%'")).ShouldBe(1);
    }

    [Fact]
    public async Task The_application_account_cannot_delete_the_history_of_schema_changes() =>
        (await database.AsApplicationAsync("DELETE FROM dbo.DdlHistory WHERE 1 = 0")).ShouldNotBeNull().ShouldContain("denied");

    private async Task<int> NumberAsync(string sql) =>
        Convert.ToInt32((await database.QueryAsync(sql))[0].Values.First(), System.Globalization.CultureInfo.InvariantCulture);

    private Task<int> CountAsync(string fromWhere) => NumberAsync($"SELECT COUNT(*) AS N FROM {fromWhere}");

    private Task<int> AccountAsync() => NumberAsync(
        $"INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) OUTPUT INSERTED.IDUser VALUES (3, N'{Guid.NewGuid():N}@purge.test', N'!', N'Purge')");

    private Task<int> GuestAsync(int daysAgo) => NumberAsync($"""
        INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName, IsGuest, CreatedAt) OUTPUT INSERTED.IDUser
        VALUES (1, N'{Guid.NewGuid():N}@purge.test', N'!', N'Purge', 1, DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()))
        """);

    private Task<int> VariantAsync()
    {
        var mark = Guid.NewGuid().ToString("N")[..20];
        return NumberAsync($"""
            INSERT INTO dbo.Categories (Name) VALUES (N'Purge {mark}');
            INSERT INTO dbo.Products (IDCategory, Name) VALUES (SCOPE_IDENTITY(), N'Purge {mark}');
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock) VALUES (SCOPE_IDENTITY(), N'{mark}', 1, 10);
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """);
    }

    private Task<int> TokenAsync(int user, Guid family, int daysAgo) => NumberAsync(
        "INSERT INTO dbo.RefreshTokens (IDUser, IDFamily, TokenHash, ExpiresAt) OUTPUT INSERTED.IDRefreshToken " +
        $"VALUES ({user}, '{family}', '{Guid.NewGuid():N}{Guid.NewGuid():N}', DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()))");

    private Task WebhookAsync(string message, int daysAgo) => database.ExecuteAsync(
        "INSERT INTO dbo.ReceivedWebhooks (Provider, MessageId, EventType, Payload, ReceivedAt) " +
        $"VALUES (N'Recurrente', N'{message}', N'purge-test', N'{{}}', DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()))");

    private async Task<int> CartAsync(int? user, int daysAgo, int variant)
    {
        var owner = user is { } id ? $"{id}, NULL" : "NULL, NEWID()";
        var cart = await NumberAsync(
            "INSERT INTO dbo.Carts (IDUser, GuestToken, Status, CreatedAt, LastActivityAt) OUTPUT INSERTED.IDCart " +
            $"VALUES ({owner}, N'Active', DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()), DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()))");
        await database.ExecuteAsync($"INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity) VALUES ({cart}, {variant}, 1)");
        return cart;
    }

    private async Task<int> ReservationAsync(int cart, int user, string status, int daysAgo, int variant)
    {
        var reservation = await NumberAsync(
            "INSERT INTO dbo.Reservations (IDCart, IDUser, Status, CreatedAt, ExpiresAt) OUTPUT INSERTED.IDReservation " +
            $"VALUES ({cart}, {user}, N'{status}', DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()), DATEADD(DAY, {-daysAgo}, SYSUTCDATETIME()))");
        await database.ExecuteAsync($"INSERT INTO dbo.ReservationLines (IDReservation, IDVariant, Quantity) VALUES ({reservation}, {variant}, 1)");
        return reservation;
    }

    private Task KeyAsync(string key, int expiresInHours) => database.ExecuteAsync(
        "INSERT INTO dbo.IdempotentRequests (Scope, Method, Route, IdempotencyKey, RequestHash, Status, CreatedAt, ProcessingStartedAt, ExpiresAt) " +
        $"VALUES (N'U:purge', N'POST', N'/purge', N'{key}', REPLICATE('0', 64), N'InProgress', SYSUTCDATETIME(), SYSUTCDATETIME(), DATEADD(HOUR, {expiresInHours}, SYSUTCDATETIME()))");
}
