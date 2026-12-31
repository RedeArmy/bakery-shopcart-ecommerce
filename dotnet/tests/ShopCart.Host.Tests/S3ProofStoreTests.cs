using Microsoft.Extensions.Configuration;
using ShopCart.Payments.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El almacén de comprobantes compatible con S3 (ADR-0046) y el rechazo de una configuración incompleta.</summary>
[Trait("Category", "Database")]
public sealed class S3ProofStoreTests(S3Server server) : IClassFixture<S3Server>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Gives_back_what_it_stored_until_it_is_removed()
    {
        var store = await StoreAsync();
        byte[] content = [1, 2, 3, 4, 5];

        var key = await store.SaveAsync(content, Cancellation);

        ProofKey.IsValid(key).ShouldBeTrue();
        using (var copy = new MemoryStream())
        {
            await using var stored = await store.OpenAsync(key, Cancellation);
            await stored.CopyToAsync(copy, Cancellation);
            copy.ToArray().ShouldBe(content);
        }

        await store.RemoveAsync(key, Cancellation);
        await Should.ThrowAsync<Amazon.S3.AmazonS3Exception>(() => store.OpenAsync(key, Cancellation));
    }

    [Fact]
    public async Task Lists_every_page_of_the_keys_stored_before_a_date()
    {
        var settings = (await server.CreateBucketAsync()).ToDictionary(setting => setting.Key, setting => setting.Value);
        using var client = S3Server.CreateClient(settings["PAYMENT_PROOFS_S3_ENDPOINT"]);
        using var paged = new S3ProofStore(client, settings["PAYMENT_PROOFS_S3_BUCKET"]) { PageSize = 2 };
        (await paged.KeysOlderThanAsync(DateTime.UtcNow.AddDays(1), Cancellation)).ShouldBeEmpty();

        var keys = new List<string>();
        for (var index = 0; index < 5; index++)
        {
            keys.Add(await paged.SaveAsync([(byte)index], Cancellation));
        }

        (await paged.KeysOlderThanAsync(DateTime.UtcNow.AddDays(1), Cancellation)).ShouldBe(keys, ignoreOrder: true);
        (await paged.KeysOlderThanAsync(DateTime.UtcNow.AddDays(-1), Cancellation)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("PAYMENT_PROOFS_S3_BUCKET", "", "*PAYMENT_PROOFS_S3_BUCKET*")]
    [InlineData("PAYMENT_PROOFS_S3_SECRET_ACCESS_KEY", "", "*PAYMENT_PROOFS_S3_SECRET_ACCESS_KEY*")]
    [InlineData("PAYMENT_PROOFS_S3_ENDPOINT", "http://storage.example.com", "*https*")]
    public async Task The_host_does_not_start_with_half_a_configuration_or_an_unencrypted_one(string name, string value, string message)
    {
        var settings = (await server.CreateBucketAsync()).Select(setting => setting.Key == name ? (name, value) : setting).ToArray();

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => FailedStart.RunAsync(settings));

        System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(message, failure.Message).ShouldBeTrue(failure.Message);
    }

    private async Task<IProofStore> StoreAsync()
    {
        var settings = await server.CreateBucketAsync();
        return ProofStorage.From(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(setting => setting.Key, setting => (string?)setting.Value))
            .Build());
    }
}
