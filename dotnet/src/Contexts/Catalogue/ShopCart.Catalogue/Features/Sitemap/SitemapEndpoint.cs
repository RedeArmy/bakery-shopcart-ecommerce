using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ShopCart.Catalogue.Infrastructure;

namespace ShopCart.Catalogue.Features.Sitemap;

/// <summary>
/// El mapa del sitio para los buscadores (TD-50): las páginas públicas y la ficha de cada producto activo, con la dirección de la
/// tienda (<c>APP_PUBLIC_URL</c>). El borde lo sirve en <c>/sitemap.xml</c>.
/// </summary>
internal static class SitemapEndpoint
{
    private static readonly string[] Pages =
        ["/", "/catalogue", "/legal/terms", "/legal/privacy", "/legal/cancellation", "/legal/complaints"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/sitemap.xml", async (CatalogueDbContext database, IConfiguration configuration, CancellationToken cancellationToken) =>
            {
                var shop = configuration["APP_PUBLIC_URL"] is { Length: > 0 } configured ? configured.TrimEnd('/') : "http://localhost:8080";
                // El formato admite 50 000 direcciones por archivo
                var products = await database.Products.Where(product => product.IsActive)
                    .OrderBy(product => product.Id).Select(product => product.Id).Take(49000).ToListAsync(cancellationToken);
                XNamespace sitemap = "http://www.sitemaps.org/schemas/sitemap/0.9";
                var document = new XElement(sitemap + "urlset",
                    Pages.Concat(products.Select(id => $"/catalogue/{id}"))
                        .Select(path => new XElement(sitemap + "url", new XElement(sitemap + "loc", shop + path))));
                return Results.Text(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + document, "application/xml", Encoding.UTF8);
            })
            .WithName("getSitemap")
            .WithTags("Catalogue")
            .WithSummary("Sitemap of the public pages")
            .Produces<string>(StatusCodes.Status200OK, "application/xml");
}
