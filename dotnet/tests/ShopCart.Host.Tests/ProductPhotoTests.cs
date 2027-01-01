// Textos y datos en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Las fotos de producto (TD-43): subir en tres tamaños, servirlas, elegir la principal y quitarlas.</summary>
[Trait("Category", "Database")]
public sealed class ProductPhotoTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("shopcart-photos-");
    private int _product;
    private string _administrator = string.Empty;

    public async ValueTask InitializeAsync()
    {
        var rows = await database.QueryAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'fotos@photos.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (3, N'fotos@photos.test', N'x', N'Photos');
            IF NOT EXISTS (SELECT 1 FROM dbo.Categories WHERE Name = N'Photo tests')
              INSERT INTO dbo.Categories (Name) VALUES (N'Photo tests');
            INSERT INTO dbo.Products (IDCategory, Name) SELECT IDCategory, CONCAT(N'Photo ', NEWID()) FROM dbo.Categories WHERE Name = N'Photo tests';
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Product, (SELECT IDUser FROM dbo.Users WHERE Email = N'fotos@photos.test') AS Admin;
            """);
        _product = (int)rows[0]["Product"]!;
        _administrator = TestTokens.Sign("Administrator", $"{rows[0]["Admin"]}");
    }

    public ValueTask DisposeAsync()
    {
        _folder.Delete(recursive: true);
        return ValueTask.CompletedTask;
    }

    private string Path => $"/api/v1/admin/products/{_product}/images";

    private async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, HttpContent? content = null, string? token = null)
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("PRODUCT_IMAGES_DIR", _folder.FullName));
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = response.Content.Headers.ContentType?.MediaType == "application/json"
            ? await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)
            : null;
        return (response.StatusCode, text is null ? null : JsonNode.Parse(text));
    }

    private static MultipartFormDataContent Photo(byte[] content, string altText = "Pastel de fresas")
    {
        var form = new MultipartFormDataContent();
        foreach (var size in new[] { "small", "medium", "large" })
        {
            form.Add(new ByteArrayContent(content), size, $"{size}.jpg");
        }

        form.Add(new StringContent(altText), "altText");
        return form;
    }

    [Fact]
    public async Task A_photo_is_uploaded_served_made_primary_and_removed()
    {
        var first = await SendAsync(HttpMethod.Post, Path, Photo(Jpeg), _administrator);
        var second = await SendAsync(HttpMethod.Post, Path, Photo(Jpeg, "Otra"), _administrator);
        first.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", "/api/v1/admin/products/{id}/images", 201, first.Body).ShouldBeEmpty();
        first.Body!["isPrimary"]!.GetValue<bool>().ShouldBeTrue();
        second.Body!["isPrimary"]!.GetValue<bool>().ShouldBeFalse();
        var url = first.Body["url"]!.GetValue<string>();
        (await SendAsync(HttpMethod.Get, url)).Status.ShouldBe(HttpStatusCode.OK);
        _folder.GetFiles().Length.ShouldBe(6);

        var promoted = await SendAsync(HttpMethod.Patch, $"{Path}/{second.Body["idProductImage"]}",
            new StringContent("""{"isPrimary":true,"altText":"Portada"}""", System.Text.Encoding.UTF8, "application/json"), _administrator);
        var removed = await SendAsync(HttpMethod.Delete, $"{Path}/{second.Body["idProductImage"]}", token: _administrator);

        promoted.Status.ShouldBe(HttpStatusCode.OK);
        removed.Status.ShouldBe(HttpStatusCode.NoContent);
        _folder.GetFiles().Length.ShouldBe(3);
        var left = await database.QueryAsync($"SELECT IsPrimary, AltText FROM dbo.ProductImages WHERE IDProduct = {_product}");
        left.ShouldHaveSingleItem()["IsPrimary"].ShouldBe(true);
        var product = await SendAsync(HttpMethod.Get, $"/api/v1/products/{_product}");
        product.Body!["images"]![0]!["altText"]!.GetValue<string>().ShouldBe("Pastel de fresas");
    }

    [Fact]
    public async Task What_is_not_a_photo_is_refused_and_leaves_nothing()
    {
        var text = await SendAsync(HttpMethod.Post, Path, Photo("<svg onload=x>"u8.ToArray()), _administrator);
        var tooBig = await SendAsync(HttpMethod.Post, Path, Photo([.. Jpeg, .. new byte[2 * 1024 * 1024]]), _administrator);
        var anonymous = await SendAsync(HttpMethod.Post, Path, Photo(Jpeg));

        text.Status.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        tooBig.Status.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        _folder.GetFiles().ShouldBeEmpty();
    }

    private static readonly byte[] Mp4 = [0, 0, 0, 24, .. "ftypisom"u8, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    private string Videos => $"/api/v1/admin/products/{_product}/videos";

    private static MultipartFormDataContent Video(byte[] video, byte[]? poster = null)
    {
        var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(video), "video", "video.mp4" },
            { new StringContent("Horneado"), "altText" },
        };
        form.Add(new ByteArrayContent(poster ?? Jpeg), "poster", "poster.jpg");
        return form;
    }

    [Fact]
    public async Task A_video_is_uploaded_served_in_parts_and_removed()
    {
        var created = await SendAsync(HttpMethod.Post, Videos, Video(Mp4), _administrator);
        created.Status.ShouldBe(HttpStatusCode.Created);
        OpenApiContract.Load().Check("POST", "/api/v1/admin/products/{id}/videos", 201, created.Body).ShouldBeEmpty();
        var url = created.Body!["url"]!.GetValue<string>();

        var product = await SendAsync(HttpMethod.Get, $"/api/v1/products/{_product}");
        product.Body!["videos"]![0]!["posterUrl"]!.GetValue<string>().ShouldBe($"{url}/poster");
        product.Body["images"]!.AsArray().ShouldBeEmpty();
        (await SendAsync(HttpMethod.Get, url)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Get, $"{url}/poster")).Status.ShouldBe(HttpStatusCode.OK);
        await using (var factory = new DatabaseApiFactory(database.ConnectionString))
        await using (var host = factory.WithWebHostBuilder(builder => builder.UseSetting("PRODUCT_IMAGES_DIR", _folder.FullName)))
        {
            using var client = host.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(4, 7);
            using var part = await client.SendAsync(request, TestContext.Current.CancellationToken);
            part.StatusCode.ShouldBe(HttpStatusCode.PartialContent);
            part.Content.Headers.ContentType!.MediaType.ShouldBe("video/mp4");
            (await part.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).ShouldBe("ftyp"u8.ToArray());
        }

        // Un video no es una foto: ni se describe ni se borra por la ruta de las fotos
        var asPhoto = await SendAsync(HttpMethod.Delete, $"{Path}/{created.Body["idProductVideo"]}", token: _administrator);
        asPhoto.Status.ShouldBe(HttpStatusCode.NotFound);
        var removed = await SendAsync(HttpMethod.Delete, $"{Videos}/{created.Body["idProductVideo"]}", token: _administrator);
        removed.Status.ShouldBe(HttpStatusCode.NoContent);
        _folder.GetFiles().ShouldBeEmpty();
        (await SendAsync(HttpMethod.Delete, $"{Videos}/{created.Body["idProductVideo"]}", token: _administrator)).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_product_keeps_two_videos_and_five_photos()
    {
        for (var index = 0; index < 2; index++)
        {
            (await SendAsync(HttpMethod.Post, Videos, Video(Mp4), _administrator)).Status.ShouldBe(HttpStatusCode.Created);
        }

        for (var index = 0; index < 5; index++)
        {
            (await SendAsync(HttpMethod.Post, Path, Photo(Jpeg), _administrator)).Status.ShouldBe(HttpStatusCode.Created);
        }

        var files = _folder.GetFiles().Length;
        var video = await SendAsync(HttpMethod.Post, Videos, Video(Mp4), _administrator);
        var photo = await SendAsync(HttpMethod.Post, Path, Photo(Jpeg), _administrator);

        video.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        photo.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        _folder.GetFiles().Length.ShouldBe(files);
    }

    [Fact]
    public async Task What_is_not_a_video_is_refused_and_leaves_nothing()
    {
        byte[] quickTime = [0, 0, 0, 20, .. "ftypqt  "u8];
        var text = await SendAsync(HttpMethod.Post, Videos, Video("<svg onload=x>"u8.ToArray()), _administrator);
        var mov = await SendAsync(HttpMethod.Post, Videos, Video(quickTime), _administrator);
        var badPoster = await SendAsync(HttpMethod.Post, Videos, Video(Mp4, [1, 2, 3]), _administrator);
        var noPoster = await SendAsync(HttpMethod.Post, Videos, new MultipartFormDataContent { { new ByteArrayContent(Mp4), "video", "v.mp4" } }, _administrator);
        var noVideo = await SendAsync(HttpMethod.Post, Videos, new MultipartFormDataContent { { new ByteArrayContent(Jpeg), "poster", "p.jpg" } }, _administrator);
        var tooBig = await SendAsync(HttpMethod.Post, Videos, Video([.. Mp4, .. new byte[21 * 1024 * 1024]]), _administrator);

        text.Status.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        mov.Status.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        badPoster.Status.ShouldBe(HttpStatusCode.UnsupportedMediaType);
        noPoster.Status.ShouldBe(HttpStatusCode.BadRequest);
        noVideo.Status.ShouldBe(HttpStatusCode.BadRequest);
        tooBig.Status.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        _folder.GetFiles().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/api/v1/catalogue/videos/..%2Fetc")]
    [InlineData("/api/v1/catalogue/videos/00000000-0000-0000-0000-000000000000")]
    [InlineData("/api/v1/catalogue/videos/00000000-0000-0000-0000-000000000000/poster")]
    public async Task An_unknown_video_is_not_found(string path) =>
        (await SendAsync(HttpMethod.Get, path)).Status.ShouldBe(HttpStatusCode.NotFound);

    [Theory]
    [InlineData("/api/v1/catalogue/images/..%2F..%2Fetc/small")]
    [InlineData("/api/v1/catalogue/images/00000000-0000-0000-0000-000000000000/huge")]
    [InlineData("/api/v1/catalogue/images/00000000-0000-0000-0000-000000000000/small")]
    public async Task An_unknown_photo_is_not_found(string path) =>
        (await SendAsync(HttpMethod.Get, path)).Status.ShouldBe(HttpStatusCode.NotFound);
}
