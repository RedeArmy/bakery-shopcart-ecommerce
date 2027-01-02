// cspell:disable
using System.Net;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La caché de las lecturas públicas del catálogo (FD-07).</summary>
public sealed class CatalogueCacheTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task A_read_is_kept_answers_304_and_a_change_from_the_panel_empties_it()
    {
        var category = (await database.QueryAsync($"""
            INSERT dbo.Categories (Name) VALUES (N'Caché {Guid.NewGuid():N}');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """))[0]["Id"]!;
        var administrator = (await database.QueryAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
            VALUES (3, N'cache-{Guid.NewGuid():N}@shopcart.test', N'x', N'Persona de prueba');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """))[0]["Id"]!.ToString()!;
        using var host = new DatabaseApiFactory(database.ConnectionString, catalogueCacheSeconds: 60);
        using var client = host.CreateClient();

        using var first = await client.GetAsync(new Uri("/api/v1/categories", UriKind.Relative), None);
        var body = await first.Content.ReadAsStringAsync(None);
        first.Headers.CacheControl!.NoCache.ShouldBeTrue();
        var tag = first.Headers.ETag.ShouldNotBeNull();

        await database.ExecuteAsync($"UPDATE dbo.Categories SET Name = N'Renombrada a mano' WHERE IDCategory = {category}");
        (await client.GetStringAsync(new Uri("/api/v1/categories", UriKind.Relative), None)).ShouldBe(body);

        using var conditional = new HttpRequestMessage(HttpMethod.Get, "/api/v1/categories");
        conditional.Headers.IfNoneMatch.Add(tag);
        using var unchanged = await client.SendAsync(conditional, None);
        unchanged.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        (await unchanged.Content.ReadAsByteArrayAsync(None)).ShouldBeEmpty();

        using var change = new HttpRequestMessage(HttpMethod.Post, "/api/v1/admin/categories")
        {
            Content = new StringContent("""{"name":"Creada desde el panel"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        change.Headers.Authorization = new("Bearer", TestTokens.Sign("Administrator", administrator));
        change.Headers.Add("Idempotency-Key", $"prueba-cache-{Guid.NewGuid():N}");
        using var created = await client.SendAsync(change, None);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);

        var after = await client.GetStringAsync(new Uri("/api/v1/categories", UriKind.Relative), None);
        after.ShouldContain("Renombrada a mano");
        after.ShouldContain("Creada desde el panel");
    }

    [Fact]
    public async Task An_error_is_not_kept()
    {
        using var host = new DatabaseApiFactory(database.ConnectionString, catalogueCacheSeconds: 60);
        using var client = host.CreateClient();

        using var missing = await client.GetAsync(new Uri("/api/v1/products/999999", UriKind.Relative), None);

        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Headers.ETag.ShouldBeNull();
    }
}
