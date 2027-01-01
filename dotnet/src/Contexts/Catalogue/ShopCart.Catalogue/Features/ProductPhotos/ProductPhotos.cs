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

public sealed record VideoResponse(int IdProductVideo, string Url, string PosterUrl, string? AltText);

public static class PhotoRules
{
    public const int MaxPerProduct = 5;
    public const int MaxVideosPerProduct = 2;

    public static readonly DomainError NotFound = new("NOT_FOUND", "Image not found");
    public static readonly DomainError TooMany = new("BUSINESS_RULE_VIOLATION", "A product keeps at most 5 images.");
    public static readonly DomainError TooManyVideos = new("BUSINESS_RULE_VIOLATION", "A product keeps at most 2 videos.");
    public static readonly DomainError VideoNotFound = new("NOT_FOUND", "Video not found");

    public static string UrlOf(string key) => $"/api/v1/catalogue/images/{key}/medium";

    public static string VideoUrlOf(string key) => $"/api/v1/catalogue/videos/{key}";

    /// <summary>MP4 o WebM según los primeros bytes; nulo si no es ninguno. Un .mov o una foto HEIC no se aceptan.</summary>
    public static string? VideoType(ReadOnlySpan<byte> content)
    {
        if (content.Length >= 12 && content[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = content[8..12];
            return brand.SequenceEqual("qt  "u8) || brand.SequenceEqual("heic"u8) || brand.SequenceEqual("avif"u8) ? null : "video/mp4";
        }

        return content.Length >= 4 && content[0] == 0x1A && content[1] == 0x45 && content[2] == 0xDF && content[3] == 0xA3 ? "video/webm" : null;
    }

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

/// <summary>Las fotos y los videos de un producto: subir, elegir la foto principal, describir y quitar (TD-43, ADR-0053).</summary>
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

                var existing = await database.ProductImages.Where(image => image.ProductId == productId && image.Kind == MediaKinds.Image).Select(image => image.SortOrder).ToListAsync(token);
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

    public async Task<Result<VideoResponse>> AddVideoAsync(
        int actor, int productId, byte[] video, byte[] poster, string? altText, CancellationToken cancellationToken)
    {
        var key = Guid.NewGuid().ToString("D");
        var saved = false;
        try
        {
            await store.SaveAsync(ImageNames.Of(key, ImageNames.Video), video, cancellationToken);
            await store.SaveAsync(ImageNames.Of(key, ImageNames.Poster), poster, cancellationToken);

            var result = await writer.RunAsync(actor, async token =>
            {
                if (await writer.LockAsync(productId, token) is null)
                {
                    return Result.Failure<VideoResponse>(ProductRules.NotFound);
                }

                var existing = await database.ProductImages
                    .Where(row => row.ProductId == productId && row.Kind == MediaKinds.Video).Select(row => row.SortOrder).ToListAsync(token);
                if (existing.Count >= PhotoRules.MaxVideosPerProduct)
                {
                    return Result.Failure<VideoResponse>(PhotoRules.TooManyVideos);
                }

                var row = new ProductImageRow
                {
                    ProductId = productId,
                    Kind = MediaKinds.Video,
                    Url = PhotoRules.VideoUrlOf(key),
                    StorageKey = key,
                    AltText = altText,
                    SortOrder = (byte)(existing.Count == 0 ? 0 : Math.Min(existing.Max() + 1, byte.MaxValue)),
                };
                database.ChangeTracker.Clear();
                database.ProductImages.Add(row);
                await database.SaveChangesAsync(token);
                database.Record(actor, Subject, row.Id, "Create", null, new { IDProduct = productId, row.Kind, row.AltText });
                return Result.Success(new VideoResponse(row.Id, row.Url, row.Url + "/poster", row.AltText));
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
            var row = await FindAsync(productId, imageId, MediaKinds.Image, token);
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

    public async Task<Result<bool>> RemoveAsync(int actor, int productId, int imageId, string kind, CancellationToken cancellationToken)
    {
        string? key = null;
        var result = await writer.RunAsync(actor, async token =>
        {
            var row = await FindAsync(productId, imageId, kind, token);
            if (row is null)
            {
                return Result.Failure<bool>(kind == MediaKinds.Video ? PhotoRules.VideoNotFound : PhotoRules.NotFound);
            }

            key = row.StorageKey;
            await database.ProductImages.Where(image => image.Id == imageId).ExecuteDeleteAsync(token);
            if (row.IsPrimary)
            {
                var next = await database.ProductImages.Where(image => image.ProductId == productId && image.Kind == MediaKinds.Image)
                    .OrderBy(image => image.SortOrder).ThenBy(image => image.Id).Select(image => (int?)image.Id).FirstOrDefaultAsync(token);
                await database.ProductImages.Where(image => image.Id == next)
                    .ExecuteUpdateAsync(set => set.SetProperty(image => image.IsPrimary, true), token);
            }

            database.Record(actor, Subject, imageId, "Update", new { IDProduct = productId, row.Kind, row.AltText }, new { Removed = true });
            return Result.Success(true);
        }, cancellationToken);

        // Después de confirmar: si esto falla queda un archivo sin uso, nunca una foto rota
        if (result.IsSuccess && key is not null)
        {
            await RemoveFilesAsync(key, cancellationToken);
        }

        return result;
    }

    private async Task<ProductImageRow?> FindAsync(int productId, int imageId, string kind, CancellationToken cancellationToken) =>
        await writer.LockAsync(productId, cancellationToken) is null
            ? null
            : await database.ProductImages.SingleOrDefaultAsync(image => image.Id == imageId && image.ProductId == productId && image.Kind == kind, cancellationToken);

    private async Task RemoveFilesAsync(string key, CancellationToken cancellationToken)
    {
        foreach (var size in (string[])[.. ImageNames.Sizes, ImageNames.Video, ImageNames.Poster])
        {
            await store.RemoveAsync(ImageNames.Of(key, size), cancellationToken);
        }
    }
}
