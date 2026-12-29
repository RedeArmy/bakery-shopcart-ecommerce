using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Infrastructure;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>La limpieza de comprobantes sin registro (antes <c>sweepOrphanProofs</c> en Express), sobre una carpeta propia.</summary>
[Trait("Category", "Database")]
public sealed class OrphanProofSweepTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("shopcart-sweep-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Only_old_files_with_the_form_of_a_key_and_no_record_are_removed()
    {
        var orphan = Save(Guid.NewGuid().ToString("D"), daysAgo: 2);
        var waiting = Save(Guid.NewGuid().ToString("D"), daysAgo: 0);
        var other = Save(".owned", daysAgo: 30);

        await SweepAsync();

        File.Exists(orphan).ShouldBeFalse();
        File.Exists(waiting).ShouldBeTrue();
        File.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public async Task With_too_many_orphans_nothing_is_removed()
    {
        var files = Enumerable.Range(0, 26).Select(_ => Save(Guid.NewGuid().ToString("D"), daysAgo: 2)).ToList();

        await SweepAsync();

        files.ShouldAllBe(file => File.Exists(file));
    }

    private string Save(string name, int daysAgo)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, "x");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysAgo));
        return path;
    }

    private async Task SweepAsync()
    {
        using var root = new DatabaseApiFactory(database.ConnectionString);
        using WebApplicationFactory<Program> host = root.WithWebHostBuilder(builder => builder.UseSetting("PAYMENT_PROOFS_DIR", _directory));
        await host.Services.GetRequiredService<OrphanProofSweep>().RunAsync(TestContext.Current.CancellationToken);
    }
}
