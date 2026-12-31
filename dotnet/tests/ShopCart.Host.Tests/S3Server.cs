using Amazon.Runtime;
using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace ShopCart.Host.Tests;

/// <summary>
/// Un almacén compatible con S3 en un contenedor. No comprueba las llaves ni las firmas: eso solo se ve contra el proveedor real.
/// </summary>
public sealed class S3Server : IAsyncLifetime
{
    private const int Port = 9090;

    private readonly IContainer _container = new ContainerBuilder("adobe/s3mock:5.2.3")
        .WithPortBinding(Port, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(Port).ForPath("/")))
        .Build();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public static AmazonS3Client CreateClient(string endpoint) => new(
        new BasicAWSCredentials("test", "test"),
        new AmazonS3Config { ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1" });

    /// <summary>Un bucket vacío y los ajustes con los que el Host lo usa.</summary>
    public async Task<(string Key, string Value)[]> CreateBucketAsync()
    {
        var endpoint = new UriBuilder(Uri.UriSchemeHttp, _container.Hostname, _container.GetMappedPublicPort(Port)).Uri.AbsoluteUri;
        var bucket = $"proofs-{Guid.NewGuid():N}";
        using var client = CreateClient(endpoint);
        await client.PutBucketAsync(bucket, TestContext.Current.CancellationToken);
        return
        [
            ("PAYMENT_PROOFS_S3_ENDPOINT", endpoint),
            ("PAYMENT_PROOFS_S3_REGION", "us-east-1"),
            ("PAYMENT_PROOFS_S3_BUCKET", bucket),
            ("PAYMENT_PROOFS_S3_ACCESS_KEY_ID", "test"),
            ("PAYMENT_PROOFS_S3_SECRET_ACCESS_KEY", "test"),
        ];
    }
}
