using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.SearchProducts;

/// <summary>
/// Búsqueda del catálogo. Un producto aparece si tiene al menos una variante activa que cumpla los filtros de precio; sus
/// precios y su disponibilidad se calculan solo con esas variantes. La disponibilidad es el mayor número de paquetes comprables de
/// una variante, porque las variantes de un producto comparten existencia y no se suman (ADR-0031). La administración la pide con
/// <c>IncludeInactive</c> y ve también lo desactivado.
/// </summary>
internal sealed class SearchProductsHandler(CatalogueDbContext database)
    : IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>>
{
    // Ni mayúsculas ni tildes: quien escribe «navideno» o «humedo» busca «navideño» y «húmedo». La «ñ» cuenta como «n»
    private const string AccentInsensitive = "Latin1_General_100_CI_AI";

    public async Task<PagedResult<ProductSummaryResponse>> HandleAsync(SearchProductsQuery query, CancellationToken cancellationToken)
    {
        var priced = await PricedProducts(query, cancellationToken);

        var total = await priced.CountAsync(cancellationToken);
        var rows = await Sort(priced, query.Sort)
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .Select(row => new
            {
                row.Id,
                row.CategoryId,
                row.CategoryName,
                row.Name,
                row.Description,
                row.LeadTimeDays,
                row.IsActive,
                PrimaryImageUrl = database.ProductImages
                    .Where(image => image.ProductId == row.Id && image.Kind == MediaKinds.Image)
                    .OrderByDescending(image => image.IsPrimary)
                    .ThenBy(image => image.SortOrder)
                    .ThenBy(image => image.Id)
                    .Select(image => image.Url)
                    .FirstOrDefault(),
                row.MinPrice,
                row.MaxPrice,
                row.Available,
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new ProductSummaryResponse(
                row.Id,
                row.CategoryId,
                row.CategoryName,
                row.Name,
                row.Description,
                row.LeadTimeDays,
                row.IsActive,
                row.PrimaryImageUrl,
                row.MinPrice.ToString("F2", CultureInfo.InvariantCulture),
                row.MaxPrice.ToString("F2", CultureInfo.InvariantCulture),
                row.Available))
            .ToList();

        // El total es el de la búsqueda, no el de la página: una página más allá de la última sigue informando cuántos hay
        // (el procedimiento lo leía de las filas de la página y daba 0, con lo que la interfaz mostraba "0 resultados")
        return new PagedResult<ProductSummaryResponse>(items, query.Page, query.Size, total);
    }

    private async Task<IQueryable<PricedProduct>> PricedProducts(SearchProductsQuery query, CancellationToken cancellationToken)
    {
        // Una categoría incluye a sus descendientes: quien busca "Tortas" espera ver también "Tortas de boda"
        var categoryIds = query.CategoryId is { } root ? await WithDescendants(root, cancellationToken) : null;
        var text = query.Text;

        var includeInactive = query.IncludeInactive;

        var variants = database.Variants.Where(variant => variant.IsActive || includeInactive);
        if (query.MinPrice is { } min)
        {
            variants = variants.Where(variant => variant.Price >= min);
        }

        if (query.MaxPrice is { } max)
        {
            variants = variants.Where(variant => variant.Price <= max);
        }

        var priced =
            from product in database.Products
            join category in database.Categories on product.CategoryId equals category.Id
            join variant in variants on product.Id equals variant.ProductId
            join holder in database.Variants on variant.StockHolderId equals holder.Id
            where (product.IsActive || includeInactive)
                && (categoryIds == null || categoryIds.Contains(product.CategoryId))
                // Contains y no un patrón LIKE: el texto del usuario no se interpreta como comodines
                && (text == null
                    || EF.Functions.Collate(product.Name, AccentInsensitive).Contains(text)
                    || EF.Functions.Collate(product.Description ?? string.Empty, AccentInsensitive).Contains(text)
                    || EF.Functions.Collate(category.Name, AccentInsensitive).Contains(text))
            group new { variant.Price, Packs = (holder.OnHandStock - holder.ReservedStock) / variant.UnitsPerPack }
                by new { product.Id, product.CategoryId, product.Name, product.Description, product.LeadTimeDays, product.IsActive, CategoryName = category.Name }
            into grouped
            select new PricedProduct
            {
                Id = grouped.Key.Id,
                CategoryId = grouped.Key.CategoryId,
                CategoryName = grouped.Key.CategoryName,
                Name = grouped.Key.Name,
                Description = grouped.Key.Description,
                LeadTimeDays = grouped.Key.LeadTimeDays,
                IsActive = grouped.Key.IsActive,
                MinPrice = grouped.Min(item => item.Price),
                MaxPrice = grouped.Max(item => item.Price),
                Available = grouped.Max(item => item.Packs),
            };

        return query.InStockOnly ? priced.Where(row => row.Available > 0) : priced;
    }

    // El orden se elige entre cuatro expresiones fijas y siempre termina en nombre e identificador, para que las páginas no se mezclen
    private static IOrderedQueryable<PricedProduct> Sort(IQueryable<PricedProduct> source, ProductSort sort) => sort switch
    {
        ProductSort.PriceAscending => source.OrderBy(row => row.MinPrice).ThenBy(row => row.Name).ThenBy(row => row.Id),
        ProductSort.PriceDescending => source.OrderByDescending(row => row.MaxPrice).ThenBy(row => row.Name).ThenBy(row => row.Id),
        ProductSort.Newest => source.OrderByDescending(row => row.Id).ThenBy(row => row.Name),
        _ => source.OrderBy(row => row.Name).ThenBy(row => row.Id),
    };

    private async Task<List<int>> WithDescendants(int rootId, CancellationToken cancellationToken)
    {
        var links = await database.Categories
            .Select(category => new { category.Id, category.ParentId })
            .ToListAsync(cancellationToken);
        var childrenOf = links.Where(link => link.ParentId.HasValue).ToLookup(link => link.ParentId!.Value, link => link.Id);

        // Como el procedimiento, la raíz solo cuenta si existe, y los descendientes se toman estén activos o no
        var found = new List<int>();
        var pending = new Queue<int>(links.Where(link => link.Id == rootId).Select(link => link.Id));
        while (pending.TryDequeue(out var id))
        {
            found.Add(id);
            foreach (var child in childrenOf[id])
            {
                pending.Enqueue(child);
            }
        }

        return found;
    }

    private sealed class PricedProduct
    {
        public int Id { get; init; }

        public int CategoryId { get; init; }

        public string CategoryName { get; init; } = string.Empty;

        public string Name { get; init; } = string.Empty;

        public string? Description { get; init; }

        public byte LeadTimeDays { get; init; }

        public bool IsActive { get; init; }

        public decimal MinPrice { get; init; }

        public decimal MaxPrice { get; init; }

        public int Available { get; init; }
    }
}
