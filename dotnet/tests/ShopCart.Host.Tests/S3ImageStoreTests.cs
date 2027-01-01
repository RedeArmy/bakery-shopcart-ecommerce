using Microsoft.Extensions.Configuration;
using ShopCart.Catalogue.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Las fotos y los videos en un almacén compatible con S3 (ADR-0052, ADR-0053): un video se lee desde donde se pida.</summary>
[Trait("Category", "Database")]
public sealed class S3ImageStoreTests(S3Server server) : IClassFixture<S3Server>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_a_stored_video_from_any_position()
    {
        var settings = (await server.CreateBucketAsync())
            .ToDictionary(setting => setting.Key.Replace("PAYMENT_PROOFS", "PRODUCT_IMAGES", StringComparison.Ordinal), setting => (string?)setting.Value);
        var store = ImageStorage.From(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        var name = ImageNames.Of(Guid.NewGuid().ToString("D"), ImageNames.Video);
        byte[] content = [.. Enumerable.Range(0, 100).Select(index => (byte)index)];

        await store.SaveAsync(name, content, Cancellation);

        (await store.ReadAsync(name, Cancellation)).ShouldBe(content);
        await using (var stream = (await store.OpenAsync(name, Cancellation))!)
        {
            stream.Length.ShouldBe(100);
            stream.Seek(90, SeekOrigin.Begin).ShouldBe(90);
            using var tail = new MemoryStream();
            await stream.CopyToAsync(tail, Cancellation);
            tail.ToArray().ShouldBe(content[90..]);

            stream.Seek(-100, SeekOrigin.Current).ShouldBe(0);
            var head = new byte[4];
            await stream.ReadExactlyAsync(head, Cancellation);
            head.ShouldBe(content[..4]);
            stream.Position.ShouldBe(4);
            Should.Throw<NotSupportedException>(() => stream.Write(head, 0, 1));
        }

        await store.RemoveAsync(name, Cancellation);
        (await store.ReadAsync(name, Cancellation)).ShouldBeNull();
        (await store.OpenAsync(name, Cancellation)).ShouldBeNull();
    }
}
