using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.FileUploads;
using ShopCart.WebKernel.Idempotency;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Catalogue.Features.ProductPhotos;

internal static class ProductPhotoEndpoints
{
    // Cada tamaño por separado; los tres caben en el tope del cuerpo de 6 MB
    private const int MaxBytes = 3 * 512 * 1024;
    private const int MaxAltText = 200;
    private const int MaxVideoBytes = 20 * 1024 * 1024;

    public static void MapAdministration(RouteGroupBuilder group, RateLimitPolicy write)
    {
        group.MapPost("/products/{id}/images", async (HttpContext context, string id, ProductPhotoService service, CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                if (!context.Request.HasFormContentType)
                {
                    return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "Send the photo as multipart/form-data");
                }

                var form = await context.Request.ReadFormAsync(cancellationToken);
                var contents = new List<byte[]>();
                foreach (var size in ImageNames.Sizes)
                {
                    if (form.Files.GetFile(size) is not { } file)
                    {
                        return ApiResults.ValidationFailed(context, [new ValidationIssue(size, $"The {size} file is required")]);
                    }

                    using var copy = new MemoryStream();
                    await file.CopyToAsync(copy, cancellationToken);
                    var content = copy.ToArray();
                    if (PhotoRules.ContentType(content) is null)
                    {
                        return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "Only JPEG and WebP images are accepted");
                    }

                    contents.Add(content);
                }

                var altText = form["altText"].ToString().Trim();
                if (altText.Length > MaxAltText)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue("altText", $"altText must have at most {MaxAltText} characters")]);
                }

                var result = await service.AddAsync(
                    context.ActorId(), product, new PhotoFiles(contents[0], contents[1], contents[2]), altText.Length == 0 ? null : altText, cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireFileUpload(ImageNames.Sizes, "PRODUCT_IMAGE_MAX_BYTES", MaxBytes)
            .RequireIdempotency(required: true)
            .DisableAntiforgery()
            .WithName("adminAddProductImage")
            .WithTags("Catalogue")
            .WithSummary("Upload a product photo in three sizes")
            .Produces<PhotoResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status413PayloadTooLarge)
            .Produces<ApiErrorBody>(StatusCodes.Status415UnsupportedMediaType)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);

        group.MapPatch("/products/{id}/images/{imageId}", async (
                HttpContext context, string id, string imageId, ProductPhotoService service, CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                if (WriteRequests.ReadId(context, imageId, out var image) is { } invalidImage)
                {
                    return invalidImage;
                }

                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var altText = body.OptionalTrimmed("altText");
                var isPrimary = body.RequiredFlag("isPrimary");
                if (altText?.Length > MaxAltText)
                {
                    body.Fail("altText", $"altText must have at most {MaxAltText} characters");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await service.ChangeAsync(
                    context.ActorId(), product, image, string.IsNullOrEmpty(altText) ? null : altText, isPrimary, cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: true)
            .WithName("adminUpdateProductImage")
            .WithTags("Catalogue")
            .WithSummary("Describe a photo or make it the main one")
            .Produces<PhotoResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);

        group.MapDelete("/products/{id}/images/{imageId}", async (
                HttpContext context, string id, string imageId, ProductPhotoService service, CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                if (WriteRequests.ReadId(context, imageId, out var image) is { } invalidImage)
                {
                    return invalidImage;
                }

                var result = await service.RemoveAsync(context.ActorId(), product, image, MediaKinds.Image, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeleteProductImage")
            .WithTags("Catalogue")
            .WithSummary("Remove a photo")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
    }

    public static void MapVideoAdministration(RouteGroupBuilder group, RateLimitPolicy write)
    {
        group.MapPost("/products/{id}/videos", async (HttpContext context, string id, ProductPhotoService service, CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                if (!context.Request.HasFormContentType)
                {
                    return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "Send the video as multipart/form-data");
                }

                var form = await context.Request.ReadFormAsync(cancellationToken);
                if (form.Files.GetFile(ImageNames.Video) is not { } videoFile)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue(ImageNames.Video, "The video file is required")]);
                }

                if (form.Files.GetFile(ImageNames.Poster) is not { } posterFile)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue(ImageNames.Poster, "The poster file is required")]);
                }

                var video = await ReadAsync(videoFile, cancellationToken);
                var poster = await ReadAsync(posterFile, cancellationToken);
                if (PhotoRules.VideoType(video) is null || PhotoRules.ContentType(poster) is null)
                {
                    return ApiResults.Failure(context, StatusCodes.Status415UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE", "Only MP4 and WebM videos with a JPEG or WebP poster are accepted");
                }

                var altText = form["altText"].ToString().Trim();
                if (altText.Length > MaxAltText)
                {
                    return ApiResults.ValidationFailed(context, [new ValidationIssue("altText", $"altText must have at most {MaxAltText} characters")]);
                }

                var result = await service.AddVideoAsync(
                    context.ActorId(), product, video, poster, altText.Length == 0 ? null : altText, cancellationToken);
                return result.IsSuccess
                    ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created)
                    : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireFileUpload([ImageNames.Video, ImageNames.Poster], "PRODUCT_VIDEO_MAX_BYTES", MaxVideoBytes)
            .RequireIdempotency(required: true)
            .DisableAntiforgery()
            .WithName("adminAddProductVideo")
            .WithTags("Catalogue")
            .WithSummary("Upload a product video and its poster")
            .Produces<VideoResponse>(StatusCodes.Status201Created)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorBody>(StatusCodes.Status413PayloadTooLarge)
            .Produces<ApiErrorBody>(StatusCodes.Status415UnsupportedMediaType)
            .Produces<ApiErrorBody>(StatusCodes.Status422UnprocessableEntity);

        group.MapDelete("/products/{id}/videos/{videoId}", async (
                HttpContext context, string id, string videoId, ProductPhotoService service, CancellationToken cancellationToken) =>
            {
                if (WriteRequests.ReadId(context, id, out var product) is { } invalid)
                {
                    return invalid;
                }

                if (WriteRequests.ReadId(context, videoId, out var video) is { } invalidVideo)
                {
                    return invalidVideo;
                }

                var result = await service.RemoveAsync(context.ActorId(), product, video, MediaKinds.Video, cancellationToken);
                return result.IsSuccess ? Results.NoContent() : CatalogueHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Administrator)
            .RequireRateLimit(write)
            .RequireIdempotency(required: false)
            .WithName("adminDeleteProductVideo")
            .WithTags("Catalogue")
            .WithSummary("Remove a video")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
    }

    private static async Task<byte[]> ReadAsync(IFormFile file, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream((int)file.Length);
        await file.CopyToAsync(copy, cancellationToken);
        return copy.ToArray();
    }

    /// <summary>Los videos se sirven por trozos, que es como el navegador los pide para adelantarlos.</summary>
    private static void MapPublicVideos(IEndpointRouteBuilder group)
    {
        group.MapGet("/catalogue/videos/{key}", async (HttpContext context, string key, IImageStore store, CancellationToken cancellationToken) =>
            {
                var content = ImageNames.IsKey(key) ? await store.OpenAsync(ImageNames.Of(key, ImageNames.Video), cancellationToken) : null;
                if (content is null)
                {
                    return ApiResults.Failure(context, StatusCodes.Status404NotFound, PhotoRules.VideoNotFound.Code, PhotoRules.VideoNotFound.Message);
                }

                var head = new byte[12];
                var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
                content.Position = 0;
                context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                return Results.Stream(content, PhotoRules.VideoType(head.AsSpan(0, read)) ?? "application/octet-stream", enableRangeProcessing: true);
            })
            .WithName("getProductVideo")
            .WithTags("Catalogue")
            .WithSummary("A product video")
            .Produces(StatusCodes.Status200OK, contentType: "video/mp4")
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);

        group.MapGet("/catalogue/videos/{key}/poster", async (HttpContext context, string key, IImageStore store, CancellationToken cancellationToken) =>
            {
                var content = ImageNames.IsKey(key) ? await store.ReadAsync(ImageNames.Of(key, ImageNames.Poster), cancellationToken) : null;
                if (content is null)
                {
                    return ApiResults.Failure(context, StatusCodes.Status404NotFound, PhotoRules.VideoNotFound.Code, PhotoRules.VideoNotFound.Message);
                }

                context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                return Results.Bytes(content, PhotoRules.ContentType(content) ?? "application/octet-stream");
            })
            .WithName("getProductVideoPoster")
            .WithTags("Catalogue")
            .WithSummary("The still image of a product video")
            .Produces(StatusCodes.Status200OK, contentType: "image/webp")
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
    }

    /// <summary>Las fotos son públicas y su clave es nueva en cada subida, así que el navegador puede guardarlas un año.</summary>
    public static void MapPublic(IEndpointRouteBuilder group)
    {
        MapPublicVideos(group);
        group.MapGet("/catalogue/images/{key}/{size}", async (
                HttpContext context, string key, string size, IImageStore store, CancellationToken cancellationToken) =>
            {
                var content = ImageNames.IsValid(key, size) ? await store.ReadAsync(ImageNames.Of(key, size), cancellationToken) : null;
                if (content is null)
                {
                    return ApiResults.Failure(context, StatusCodes.Status404NotFound, PhotoRules.NotFound.Code, PhotoRules.NotFound.Message);
                }

                context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                return Results.Bytes(content, PhotoRules.ContentType(content) ?? "application/octet-stream");
            })
            .WithName("getProductImage")
            .WithTags("Catalogue")
            .WithSummary("A product photo")
            .Produces(StatusCodes.Status200OK, contentType: "image/webp")
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
    }
}
