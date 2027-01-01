using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.GetProduct;

internal sealed class GetProductHandler(CatalogueDbContext database)
    : IQueryHandler<GetProductQuery, Result<ProductDetailResponse>>
{
    public static readonly DomainError NotFound = new("NOT_FOUND", "Product not found.");

    public async Task<Result<ProductDetailResponse>> HandleAsync(GetProductQuery query, CancellationToken cancellationToken)
    {
        var includeInactive = query.IncludeInactive;

        // Un producto desactivado no existe para el público; la administración sí lo ve
        var product = await (
            from p in database.Products
            join c in database.Categories on p.CategoryId equals c.Id
            where p.Id == query.ProductId && (p.IsActive || includeInactive)
            select new { Product = p, CategoryName = c.Name }).FirstOrDefaultAsync(cancellationToken);
        if (product is null)
        {
            return Result.Failure<ProductDetailResponse>(NotFound);
        }

        var images = await database.ProductImages
            .Where(image => image.ProductId == query.ProductId && image.Kind == MediaKinds.Image)
            .OrderByDescending(image => image.IsPrimary)
            .ThenBy(image => image.SortOrder)
            .ThenBy(image => image.Id)
            .Select(image => new ProductImageResponse(image.Id, image.Url, image.SortOrder, image.IsPrimary, image.AltText))
            .ToListAsync(cancellationToken);

        var videos = await database.ProductImages
            .Where(video => video.ProductId == query.ProductId && video.Kind == MediaKinds.Video)
            .OrderBy(video => video.SortOrder)
            .ThenBy(video => video.Id)
            .Select(video => new ProductVideoResponse(video.Id, video.Url, video.Url + "/poster", video.AltText))
            .ToListAsync(cancellationToken);

        var variants = await (
            from v in database.Variants
            join holder in database.Variants on v.StockHolderId equals holder.Id
            where v.ProductId == query.ProductId && (v.IsActive || includeInactive)
            orderby v.Id
            select new
            {
                v.Id,
                v.Sku,
                v.Price,
                v.UnitsPerPack,
                v.StockHolderId,
                holder.OnHandStock,
                holder.ReservedStock,
                v.IsActive,
            }).ToListAsync(cancellationToken);

        var attributes = (await (
            from link in database.VariantAttributes
            join attribute in database.Attributes on link.AttributeId equals attribute.Id
            where database.Variants.Any(v => v.Id == link.VariantId && v.ProductId == query.ProductId)
            orderby attribute.Name
            select new { link.VariantId, attribute.Name, link.Value }).ToListAsync(cancellationToken))
            .ToLookup(row => row.VariantId, row => new VariantAttributeResponse(row.Name, row.Value));

        return Result.Success(new ProductDetailResponse(
            product.Product.Id,
            product.Product.CategoryId,
            product.CategoryName,
            product.Product.Name,
            product.Product.Description,
            product.Product.LeadTimeDays,
            product.Product.IsActive,
            product.Product.RowVersion,
            images,
            [.. variants.Select(v => new VariantResponse(
                v.Id,
                v.Sku,
                // Los importes viajan como texto con dos decimales, nunca como número JSON (ADR-0020)
                v.Price.ToString("F2", CultureInfo.InvariantCulture),
                v.UnitsPerPack,
                v.StockHolderId,
                v.OnHandStock,
                v.OnHandStock / v.UnitsPerPack,
                v.OnHandStock % v.UnitsPerPack,
                (v.OnHandStock - v.ReservedStock) / v.UnitsPerPack,
                v.IsActive,
                attributes.Contains(v.Id) ? [.. attributes[v.Id]] : null))],
            videos.Count > 0 ? videos : null));
    }
}
