using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace ShopCart.Payments.Infrastructure;

/// <summary>
/// Los comprobantes en su volumen privado (ADR-0018). El nombre en disco es un UUID que genera el servidor: el que eligió el cliente
/// jamás forma parte de una ruta. Los huérfanos los borra el trabajo <c>sweepOrphanProofs</c>, que sigue en Express.
/// </summary>
internal sealed partial class ProofFiles(IConfiguration configuration)
{
    private const string DefaultDirectory = "/data/payment-proofs";

    private readonly string _directory = configuration["PAYMENT_PROOFS_DIR"] is { Length: > 0 } configured ? configured : DefaultDirectory;

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex KeyFormat();

    public async Task<string> SaveAsync(byte[] content, CancellationToken cancellationToken)
    {
        var key = Guid.NewGuid().ToString("D");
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

    public FileStream Open(string key) => new(PathOf(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);

    public void Remove(string key) => File.Delete(PathOf(key));

    private string PathOf(string key) =>
        KeyFormat().IsMatch(key) ? Path.Combine(_directory, key) : throw new InvalidOperationException("Invalid storage key");
}
