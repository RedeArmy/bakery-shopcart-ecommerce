// cspell:disable
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El mapa del sitio que leen los buscadores (TD-50).</summary>
public sealed class SitemapTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    [Fact]
    public async Task It_lists_the_public_pages_and_the_active_products_only()
    {
        var rows = await database.QueryAsync("""
            INSERT dbo.Categories (Name) VALUES (N'Mapa del sitio');
            DECLARE @category INT = SCOPE_IDENTITY();
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@category, N'Visible', 1);
            DECLARE @visible INT = SCOPE_IDENTITY();
            INSERT dbo.Products (IDCategory, Name, IsActive) VALUES (@category, N'Retirado', 0);
            SELECT @visible AS Visible, CAST(SCOPE_IDENTITY() AS INT) AS Retired;
            """);
        using var client = database.CreateClient();

        using var response = await client.GetAsync(new Uri("/api/v1/sitemap.xml", UriKind.Relative), TestContext.Current.CancellationToken);
        var xml = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/xml");
        xml.ShouldContain("/legal/privacy</loc>");
        xml.ShouldContain($"/catalogue/{rows[0]["Visible"]}</loc>");
        xml.ShouldNotContain($"/catalogue/{rows[0]["Retired"]}</loc>");
    }
}
