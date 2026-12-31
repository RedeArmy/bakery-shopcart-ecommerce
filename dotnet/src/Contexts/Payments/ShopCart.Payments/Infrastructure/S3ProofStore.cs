using Amazon.S3;
using Amazon.S3.Model;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Los comprobantes en un bucket privado compatible con S3 (ADR-0046). Nunca se entregan direcciones del almacén: la descarga sigue
/// pasando por la API, que comprueba quién la pide.
/// </summary>
internal sealed class S3ProofStore(IAmazonS3 client, string bucket) : IProofStore, IDisposable
{
    /// <summary>Objetos por página al listar; 1000 es el máximo de S3.</summary>
    public int PageSize { get; init; } = 1000;

    public async Task<string> SaveAsync(byte[] content, CancellationToken cancellationToken)
    {
        // La clave es nueva en cada llamada: no hay nada que sobrescribir
        var key = ProofKey.New();
        using var body = new MemoryStream(content, writable: false);
        await client.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = body,
                ContentType = "application/octet-stream",
                // La firma por trozos es propia de AWS
                UseChunkEncoding = false,
            },
            cancellationToken);
        return key;
    }

    public async Task<Stream> OpenAsync(string key, CancellationToken cancellationToken)
    {
        var stored = await client.GetObjectAsync(bucket, ProofKey.Require(key), cancellationToken);
        // Cerrar el flujo libera la conexión
        return stored.ResponseStream;
    }

    public Task RemoveAsync(string key, CancellationToken cancellationToken) =>
        client.DeleteObjectAsync(bucket, ProofKey.Require(key), cancellationToken);

    public async Task<IReadOnlyList<string>> KeysOlderThanAsync(DateTime cutoff, CancellationToken cancellationToken)
    {
        var keys = new List<string>();
        var request = new ListObjectsV2Request { BucketName = bucket, MaxKeys = PageSize };
        ListObjectsV2Response page;
        do
        {
            page = await client.ListObjectsV2Async(request, cancellationToken);
            keys.AddRange((page.S3Objects ?? [])
                .Where(stored => ProofKey.IsValid(stored.Key) && stored.LastModified?.ToUniversalTime() < cutoff)
                .Select(stored => stored.Key));
            request.ContinuationToken = page.NextContinuationToken;
        }
        while (page.IsTruncated == true);

        return keys;
    }

    public void Dispose() => client.Dispose();
}
