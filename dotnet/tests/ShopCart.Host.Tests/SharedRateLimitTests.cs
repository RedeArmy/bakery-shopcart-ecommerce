using Microsoft.Extensions.DependencyInjection;
using ShopCart.Host.Infrastructure;
using ShopCart.WebKernel.RateLimiting;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Los contadores que comparten las réplicas, en <c>dbo.RateLimitWindows</c>.</summary>
[Trait("Category", "Database")]
public sealed class SharedRateLimitTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private static readonly DateTimeOffset Start = new(2031, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Two_replicas_keep_one_count()
    {
        using var first = new DatabaseApiFactory(database.ConnectionString);
        using var second = new DatabaseApiFactory(database.ConnectionString);
        var key = Guid.NewGuid().ToString("N");

        var one = await HitAsync(first, key, Start);
        var two = await HitAsync(second, key, Start.AddSeconds(10));

        one.ShouldBe(new RateLimitHit(1, Start + Window));
        two.ShouldBe(new RateLimitHit(2, Start + Window));
    }

    [Fact]
    public async Task A_new_window_starts_when_the_previous_one_ends()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);
        var key = Guid.NewGuid().ToString("N");
        await HitAsync(host, key, Start);

        var later = await HitAsync(host, key, Start + Window);

        later.ShouldBe(new RateLimitHit(1, Start + Window + Window));
    }

    [Fact]
    public async Task Simultaneous_requests_are_all_counted()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);
        var key = Guid.NewGuid().ToString("N");

        var hits = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => HitAsync(host, key, Start)));

        hits.Select(hit => hit.Count).Order().ShouldBe(Enumerable.Range(1, 20));
    }

    [Fact]
    public async Task The_sixth_attempt_to_sign_in_is_refused_although_it_reaches_another_replica()
    {
        var scope = Guid.NewGuid().ToString("N");
        using var first = new DatabaseApiFactory(database.ConnectionString, rateLimitScope: scope);
        using var second = new DatabaseApiFactory(database.ConnectionString, rateLimitScope: scope);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            ((int)await SignInAsync(first)).ShouldNotBe(429);
        }

        ((int)await SignInAsync(second)).ShouldBe(429);
    }

    [Fact]
    public async Task The_purge_removes_only_the_windows_that_ended()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString);
        await database.ExecuteAsync("""
            DELETE FROM dbo.RateLimitWindows;
            INSERT INTO dbo.RateLimitWindows (KeyHash, Hits, ResetAt) VALUES (0x01, 1, '2000-01-01'), (0x02, 1, '2100-01-01');
            """);

        await host.Services.GetRequiredService<RateLimitPurge>().RunAsync(TestContext.Current.CancellationToken);

        var left = await database.QueryAsync("SELECT COUNT(*) AS N FROM dbo.RateLimitWindows");
        left[0]["N"].ShouldBe(1);
        await database.ExecuteAsync("DELETE FROM dbo.RateLimitWindows;");
    }

    [Theory]
    [InlineData("SELECT * FROM dbo.RateLimitWindows")]
    [InlineData("INSERT INTO dbo.RateLimitWindows (KeyHash, Hits, ResetAt) SELECT 0x03, 1, SYSUTCDATETIME() WHERE 1 = 0")]
    [InlineData("UPDATE dbo.RateLimitWindows SET Hits = Hits WHERE 1 = 0")]
    [InlineData("DELETE FROM dbo.RateLimitWindows WHERE 1 = 0")]
    public async Task The_application_account_keeps_its_own_counters(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    private static Task<RateLimitHit> HitAsync(DatabaseApiFactory host, string key, DateTimeOffset now) =>
        host.Services.GetRequiredService<SqlRateLimitStore>().HitAsync(key, Window, now, TestContext.Current.CancellationToken);

    private static async Task<System.Net.HttpStatusCode> SignInAsync(DatabaseApiFactory host)
    {
        using var client = host.CreateClient();
        using var content = new StringContent(
            """{"email":"nobody@shopcart.test","password":"not-the-password-1"}""", System.Text.Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(new Uri("/api/v1/auth/login", UriKind.Relative), content, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
