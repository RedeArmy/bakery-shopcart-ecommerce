using Microsoft.EntityFrameworkCore;
using ShopCart.Catalogue.Domain;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.PersistenceKernel;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue.Features.ProductPhotos;

/// <summary>Una foto en sus tres tamaños, que ya redujo el navegador.</summary>
public sealed record PhotoFiles(byte[] Small, byte[] Medium, byte[] Large)
{
    public IEnumerable<(string Size, byte[] Content)> All() => [("small", Small), ("medium", Medium), ("large", Large)];
}

public sealed record PhotoResponse(int IdProductImage, string Url, string? AltText, bool IsPrimary);

public static class PhotoRules
{
    public const int MaxPerProduct = 8;

    public static readonly DomainError NotFound = new("NOT_FOUND", "Image not found");
    public static readonly DomainError TooMany = new("BUSINESS_RULE_VIOLATION", "A product keeps at most 8 images.");

    public static string UrlOf(string key) => $"/api/v1/catalogue/images/{key}/medium";

    /// <summary>El tipo según los primeros bytes, no según lo que diga quien sube; nulo si no es JPEG ni WebP.</summary>
    public static string? ContentType(ReadOnlySpan<byte> content)
    {
        if (content.Length > 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF)
        {
            return "image/jpeg";
        }

        return content.Length > 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8) ? "image/webp" : null;
    }
}

/// <summary>Las fotos de un producto: subir, elegir la principal, describir y quitar (TD-43).</summary>
internal sealed class ProductPhotoService(CatalogueDbContext database, ProductWriter writer, IImageStore store)
{
    private static readonly AuditSubject Subject = new("ProductImages", "ProductImage");

    public async Task<Result<PhotoResponse>> AddAsync(int actor, int productId, PhotoFiles files, string? altText, CancellationToken cancellationToken)
    {
        var key = Guid.NewGuid().ToString("D");
        var saved = false;
        try
        {
            // Los archivos primero: una fila nunca apunta a algo que no está
            foreach (var (size, content) in files.All())
            {
                await store.SaveAsync(ImageNames.Of(key, size), content, cancellationToken);
            }

            var result = await writer.RunAsync(actor, async token =>
            {
                if (await writer.LockAsync(productId, token) is null)
                {
                    return Result.Failure<PhotoResponse>(ProductRules.NotFound);
                }

                var existing = await database.ProductImages.Where(image => image.ProductId == productId).Select(image => image.SortOrder).ToListAsync(token);
                if (existing.Count >= PhotoRules.MaxPerProduct)
                {
                    return Result.Failure<PhotoResponse>(PhotoRules.TooMany);
                }

                var row = new ProductImageRow
                {
                    ProductId = productId,
                    Url = PhotoRules.UrlOf(key),
                    StorageKey = key,
                    AltText = altText,
                    SortOrder = (byte)(existing.Count == 0 ? 0 : Math.Min(existing.Max() + 1, byte.MaxValue)),
                    IsPrimary = existing.Count == 0,
                };
                database.ChangeTracker.Clear();
                database.ProductImages.Add(row);
                await database.SaveChangesAsync(token);
                database.Record(actor, Subject, row.Id, "Create", null, new { IDProduct = productId, row.AltText, row.IsPrimary });
                return Result.Success(new PhotoResponse(row.Id, row.Url, row.AltText, row.IsPrimary));
            }, cancellationToken);
            saved = result.IsSuccess;
            return result;
        }
        finally
        {
            if (!saved)
            {
                await RemoveFilesAsync(key, CancellationToken.None);
            }
        }
    }

    public Task<Result<PhotoResponse>> ChangeAsync(int actor, int productId, int imageId, string? altText, bool makePrimary, CancellationToken cancellationToken) =>
        writer.RunAsync(actor, async token =>
        {
            var row = await FindAsync(productId, imageId, token);
            if (row is null)
            {
                return Result.Failure<PhotoResponse>(PhotoRules.NotFound);
            }

            var primary = row.IsPrimary || makePrimary;
            if (makePrimary && !row.IsPrimary)
            {
                // Antes se quita la anterior: solo puede haber una principal por producto
                await database.ProductImages.Where(image => image.ProductId == productId && image.IsPrimary)
                    .ExecuteUpdateAsync(set => set.SetProperty(image => image.IsPrimary, false), token);
            }

            await database.ProductImages.Where(image => image.Id == imageId)
                .ExecuteUpdateAsync(set => set.SetProperty(image => image.AltText, altText).SetProperty(image => image.IsPrimary, primary), token);
            database.Record(actor, Subject, imageId, "Update", new { row.AltText, row.IsPrimary }, new { AltText = altText, IsPrimary = primary });
            return Result.Success(new PhotoResponse(imageId, row.Url, altText, primary));
        }, cancellationToken);

    public async Task<Result<bool>> RemoveAsync(int actor, int productId, int imageId, CancellationToken cancellationToken)
    {
        string? key = null;
        var result = await writer.RunAsync(actor, async token =>
        {
            var row = await FindAsync(productId, imageId, token);
            if (row is null)
            {
                return Result.Failure<bool>(PhotoRules.NotFound);
            }

            key = row.StorageKey;
            await database.ProductImages.Where(image => image.Id == imageId).ExecuteDeleteAsync(token);
            if (row.IsPrimary)
            {
                var next = await database.ProductImages.Where(image => image.ProductId == productId)
                    .OrderBy(image => image.SortOrder).ThenBy(image => image.Id).Select(image => (int?)image.Id).FirstOrDefaultAsync(token);
                await database.ProductImages.Where(image => image.Id == next)
                    .ExecuteUpdateAsync(set => set.SetProperty(image => image.IsPrimary, true), token);
            }

            database.Record(actor, Subject, imageId, "Update", new { IDProduct = productId, row.AltText }, new { Removed = true });
            return Result.Success(true);
        }, cancellationToken);

        // Después de confirmar: si esto falla queda un archivo sin uso, nunca una foto rota
        if (result.IsSuccess && key is not null)
        {
            await RemoveFilesAsync(key, cancellationToken);
        }

        return result;
    }

    private async Task<ProductImageRow?> FindAsync(int productId, int imageId, CancellationToken cancellationToken) =>
        await writer.LockAsync(productId, cancellationToken) is null
            ? null
            : await database.ProductImages.SingleOrDefaultAsync(image => image.Id == imageId && image.ProductId == productId, cancellationToken);

    private async Task RemoveFilesAsync(string key, CancellationToken cancellationToken)
    {
        foreach (var size in ImageNames.Sizes)
        {
            await store.RemoveAsync(ImageNames.Of(key, size), cancellationToken);
        }
    }
}
