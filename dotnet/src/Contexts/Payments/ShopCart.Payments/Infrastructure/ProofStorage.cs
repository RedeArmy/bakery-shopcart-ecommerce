using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Elige el almacén de los comprobantes: el disco, salvo que el despliegue configure uno compatible con S3 (ADR-0046). Configurado a
/// medias el host no arranca, para que un dato bancario no acabe por descuido en el disco de un contenedor que se borra.
/// </summary>
internal static class ProofStorage
{
    private const string Endpoint = "PAYMENT_PROOFS_S3_ENDPOINT";
    private const string Region = "PAYMENT_PROOFS_S3_REGION";
    private const string Bucket = "PAYMENT_PROOFS_S3_BUCKET";
    private const string AccessKeyId = "PAYMENT_PROOFS_S3_ACCESS_KEY_ID";
    private const string SecretAccessKey = "PAYMENT_PROOFS_S3_SECRET_ACCESS_KEY";

    private static readonly string[] Settings = [Endpoint, Region, Bucket, AccessKeyId, SecretAccessKey];

    public static IProofStore From(IConfiguration configuration)
    {
        var missing = Settings.Where(name => string.IsNullOrWhiteSpace(configuration[name])).ToList();
        if (missing.Count == Settings.Length)
        {
            return new DiskProofStore(configuration);
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Payment proofs storage is half configured; also set {string.Join(", ", missing)}.");
        }

        // Las llaves dan acceso al almacén entero: fuera de la propia máquina solo viajan cifradas
        if (!Uri.TryCreate(configuration[Endpoint], UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != Uri.UriSchemeHttps && !endpoint.IsLoopback))
        {
            throw new InvalidOperationException($"{Endpoint} must be an https address.");
        }

        var client = new AmazonS3Client(
            new BasicAWSCredentials(configuration[AccessKeyId], configuration[SecretAccessKey]),
            new AmazonS3Config
            {
                ServiceURL = endpoint.AbsoluteUri,
                AuthenticationRegion = configuration[Region],
                // El bucket va en la ruta, no en el nombre del servidor
                ForcePathStyle = true,
                // Las sumas de comprobación propias de AWS no las admiten todos los almacenes compatibles
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
                Timeout = TimeSpan.FromSeconds(30),
                MaxErrorRetry = 2,
            });
        return new S3ProofStore(client, configuration[Bucket]!);
    }
}
