using System.Text.RegularExpressions;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;

namespace ShopCart.Catalogue.Infrastructure;

/// <summary>Dónde viven las fotos y los videos de producto: un directorio o un bucket privado compatible con S3. Las entrega la API.</summary>
internal interface IImageStore
{
    Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken);

    /// <summary>El contenido, o nulo si no existe.</summary>
    Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken);

    /// <summary>Un flujo con posición, para servir trozos de un video sin cargarlo entero; nulo si no existe.</summary>
    Task<Stream?> OpenAsync(string name, CancellationToken cancellationToken);

    Task RemoveAsync(string name, CancellationToken cancellationToken);
}

/// <summary>Los nombres los genera el servidor: una clave y el tamaño. Nada del cliente llega a una ruta.</summary>
internal static partial class ImageNames
{
    public static readonly IReadOnlyList<string> Sizes = ["small", "medium", "large"];

    public const string Video = "video";
    public const string Poster = "poster";

    public static string Of(string key, string size) =>
        KeyFormat().IsMatch(key) && (Sizes.Contains(size, StringComparer.Ordinal) || size is Video or Poster)
            ? $"{key}-{size}"
            : throw new InvalidOperationException("Invalid image name");

    public static bool IsValid(string key, string size) => IsKey(key) && Sizes.Contains(size, StringComparer.Ordinal);

    public static bool IsKey(string key) => KeyFormat().IsMatch(key);

    [GeneratedRegex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z")]
    private static partial Regex KeyFormat();
}

internal sealed class DiskImageStore(string directory) : IImageStore
{
    public async Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        await using var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await file.WriteAsync(content, cancellationToken);
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, name);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken) : null;
    }

    public Task<Stream?> OpenAsync(string name, CancellationToken cancellationToken)
    {
        var path = Path.Combine(directory, name);
        return Task.FromResult<Stream?>(File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : null);
    }

    public Task RemoveAsync(string name, CancellationToken cancellationToken)
    {
        if (Directory.Exists(directory))
        {
            File.Delete(Path.Combine(directory, name));
        }

        return Task.CompletedTask;
    }
}

internal sealed class S3ImageStore(IAmazonS3 client, string bucket) : IImageStore, IDisposable
{
    public async Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken)
    {
        using var body = new MemoryStream(content, writable: false);
        await client.PutObjectAsync(
            new PutObjectRequest { BucketName = bucket, Key = name, InputStream = body, ContentType = "application/octet-stream", UseChunkEncoding = false },
            cancellationToken);
    }

    public async Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            using var stored = await client.GetObjectAsync(bucket, name, cancellationToken);
            using var copy = new MemoryStream();
            await stored.ResponseStream.CopyToAsync(copy, cancellationToken);
            return copy.ToArray();
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<Stream?> OpenAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            var metadata = await client.GetObjectMetadataAsync(bucket, name, cancellationToken);
            return new S3RangeStream(client, bucket, name, metadata.ContentLength);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task RemoveAsync(string name, CancellationToken cancellationToken) => client.DeleteObjectAsync(bucket, name, cancellationToken);

    public void Dispose() => client.Dispose();
}

/// <summary>
/// Un objeto del bucket leído desde la posición que se pida: solo se descarga a partir de ahí, así que adelantar un video no vuelve
/// a bajar lo que ya pasó (la descarga del bucket se cobra).
/// </summary>
internal sealed class S3RangeStream(IAmazonS3 client, string bucket, string name, long length) : Stream
{
    private GetObjectResponse? _response;
    private long _position;

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position >= length)
        {
            return 0;
        }

        _response ??= await client.GetObjectAsync(
            new GetObjectRequest { BucketName = bucket, Key = name, ByteRange = new ByteRange(_position, length - 1) }, cancellationToken);
        var read = await _response.ResponseStream.ReadAsync(buffer, cancellationToken);
        _position += read;
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Read it asynchronously");

    public override long Seek(long offset, SeekOrigin origin)
    {
        var target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => length + offset,
        };
        if (target != _position)
        {
            _response?.Dispose();
            _response = null;
            _position = target;
        }

        return _position;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _response?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Elige el almacén por la configuración; a medias no arranca, como el de los comprobantes.</summary>
internal static class ImageStorage
{
    private const string Endpoint = "PRODUCT_IMAGES_S3_ENDPOINT";
    private const string Region = "PRODUCT_IMAGES_S3_REGION";
    private const string Bucket = "PRODUCT_IMAGES_S3_BUCKET";
    private const string AccessKeyId = "PRODUCT_IMAGES_S3_ACCESS_KEY_ID";
    private const string SecretAccessKey = "PRODUCT_IMAGES_S3_SECRET_ACCESS_KEY";
    private const string DefaultDirectory = "/data/product-images";

    private static readonly string[] Settings = [Endpoint, Region, Bucket, AccessKeyId, SecretAccessKey];

    public static IImageStore From(IConfiguration configuration)
    {
        var missing = Settings.Where(name => string.IsNullOrWhiteSpace(configuration[name])).ToList();
        if (missing.Count == Settings.Length)
        {
            return new DiskImageStore(configuration["PRODUCT_IMAGES_DIR"] is { Length: > 0 } configured ? configured : DefaultDirectory);
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Product images storage is half configured; also set {string.Join(", ", missing)}.");
        }

        if (!Uri.TryCreate(configuration[Endpoint], UriKind.Absolute, out var endpoint) || (endpoint.Scheme != Uri.UriSchemeHttps && !endpoint.IsLoopback))
        {
            throw new InvalidOperationException($"{Endpoint} must be an https address.");
        }

        var client = new AmazonS3Client(
            new BasicAWSCredentials(configuration[AccessKeyId], configuration[SecretAccessKey]),
            new AmazonS3Config
            {
                ServiceURL = endpoint.AbsoluteUri,
                AuthenticationRegion = configuration[Region],
                ForcePathStyle = true,
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                Timeout = TimeSpan.FromSeconds(30),
                MaxErrorRetry = 2,
            });
        return new S3ImageStore(client, configuration[Bucket]!);
    }
}
