using Microsoft.Extensions.Configuration;

namespace ShopCart.Payments.Infrastructure;

/// <summary>Los comprobantes en su volumen privado: una sola máquina.</summary>
internal sealed class DiskProofStore(IConfiguration configuration) : IProofStore
{
    private const string DefaultDirectory = "/data/payment-proofs";

    private readonly string _directory = configuration["PAYMENT_PROOFS_DIR"] is { Length: > 0 } configured ? configured : DefaultDirectory;

    public async Task<string> SaveAsync(byte[] content, CancellationToken cancellationToken)
    {
        var key = ProofKey.New();
        Directory.CreateDirectory(_directory);
        // CreateNew: nunca se sobrescribe un archivo. En Linux solo lo lee su dueño
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Options = FileOptions.Asynchronous };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        await using var file = new FileStream(PathOf(key), options);
        await file.WriteAsync(content, cancellationToken);
        return key;
    }

    public Task<Stream> OpenAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream>(new FileStream(PathOf(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous));

    public Task RemoveAsync(string key, CancellationToken cancellationToken)
    {
        File.Delete(PathOf(key));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> KeysOlderThanAsync(DateTime cutoff, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Directory.Exists(_directory)
            ? [.. new DirectoryInfo(_directory).EnumerateFiles()
                .Where(file => ProofKey.IsValid(file.Name) && file.LastWriteTimeUtc < cutoff)
                .Select(file => file.Name)]
            : []);

    private string PathOf(string key) => Path.Combine(_directory, ProofKey.Require(key));
}
