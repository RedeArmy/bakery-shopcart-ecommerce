using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary><c>--copy-proofs</c>: la copia de los comprobantes fuera de su almacén (ADR-0049).</summary>
public sealed class ProofBackupTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shopcart-backup-");

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task Copies_what_is_missing_keeps_what_was_removed_and_ends_without_serving()
    {
        var store = _root.CreateSubdirectory("store");
        var copy = Path.Combine(_root.FullName, "copy");
        var first = Guid.NewGuid().ToString("D");
        var second = Guid.NewGuid().ToString("D");
        await File.WriteAllBytesAsync(Path.Combine(store.FullName, first), [1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(store.FullName, ".owned"), "not a proof", TestContext.Current.CancellationToken);

        await CopyAsync(store.FullName, copy);
        File.Delete(Path.Combine(store.FullName, first));
        await File.WriteAllBytesAsync(Path.Combine(store.FullName, second), [4], TestContext.Current.CancellationToken);
        await CopyAsync(store.FullName, copy);

        Directory.GetFiles(copy).Select(Path.GetFileName).ShouldBe([first, second], ignoreOrder: true);
        (await File.ReadAllBytesAsync(Path.Combine(copy, first), TestContext.Current.CancellationToken)).ShouldBe([1, 2, 3]);
    }

    // El punto de entrada termina solo: si atendiera peticiones, la espera vencería
    private static Task CopyAsync(string store, string copy) =>
        FailedStart.RunAsync(("PAYMENT_PROOFS_DIR", store), ("copy-proofs", copy));
}
