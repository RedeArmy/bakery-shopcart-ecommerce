// Contraseñas y nombres de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopCart.Identity.Infrastructure;
using ShopCart.WebKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El tope de cálculos de contraseña a la vez: cuántos entran, qué pasa con quien no consigue turno y qué rutas lo usan.</summary>
[Trait("Category", "Database")]
public sealed class HashingGateTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Never_runs_more_at_once_than_its_slots()
    {
        using var gate = new HashingGate(2, TimeSpan.FromSeconds(30));
        var release = new TaskCompletionSource();
        var started = 0;

        var all = Enumerable.Range(0, 5)
            .Select(_ => gate.RunAsync(
                async () =>
                {
                    Interlocked.Increment(ref started);
                    await release.Task;
                    return true;
                },
                Cancellation))
            .ToList();

        // Los dos primeros entran sin esperar; los otros tres no empiezan hasta que alguien suelta su turno
        started.ShouldBe(2);
        release.SetResult();
        (await Task.WhenAll(all)).Length.ShouldBe(5);
        started.ShouldBe(5);
    }

    [Fact]
    public async Task Refuses_who_waited_too_long_and_frees_the_slot_of_a_failed_run()
    {
        using var gate = new HashingGate(1, TimeSpan.Zero);
        var release = new TaskCompletionSource<bool>();
        var holder = gate.RunAsync(() => release.Task, Cancellation);

        await Should.ThrowAsync<ServiceBusyException>(() => gate.RunAsync(() => Task.FromResult(true), Cancellation));

        release.SetException(new InvalidOperationException("a failed hash"));
        await Should.ThrowAsync<InvalidOperationException>(() => holder);
        (await gate.RunAsync(() => Task.FromResult(true), Cancellation)).ShouldBeTrue();
    }

    // Con el único turno ocupado, las tres formas de calcular un hash responden 503; al soltarlo, el inicio de sesión vuelve a contestar
    [Fact]
    public async Task Answers_503_to_sign_in_and_registration_while_every_slot_is_taken()
    {
        using var gate = new HashingGate(1, TimeSpan.Zero);
        await using var host = new DatabaseApiFactory(database.ConnectionString, staffSecondFactor: null)
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(gate))));
        using var client = host.CreateClient();
        var email = $"cupo-{Guid.NewGuid():N}@cupo.test";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
            VALUES (1, N'{email}', N'{await Argon2idPasswordHasher.HashAsync("una-clave-larga")}', N'Ana López')
            """);
        var release = new TaskCompletionSource<bool>();
        var holder = gate.RunAsync(() => release.Task, Cancellation);

        foreach (var (path, body) in new[]
        {
            ("/api/v1/auth/login", $$"""{"email":"{{email}}","password":"una-clave-larga"}"""),
            ("/api/v1/auth/login", """{"email":"nadie@cupo.test","password":"una-clave-larga"}"""),
            ("/api/v1/auth/register", """{"email":"nueva@cupo.test","password":"una-clave-larga","fullName":"Ana López","termsVersion":"2027-01-01"}"""),
        })
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var reply = await client.PostAsync(new Uri(path, UriKind.Relative), content, Cancellation);

            reply.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, body);
            reply.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(1));
            (await reply.Content.ReadAsStringAsync(Cancellation)).ShouldContain("SERVICE_BUSY");
        }

        release.SetResult(true);
        await holder;
        using var retry = new StringContent($$"""{"email":"{{email}}","password":"una-clave-larga"}""", Encoding.UTF8, "application/json");
        using var signedIn = await client.PostAsync(new Uri("/api/v1/auth/login", UriKind.Relative), retry, Cancellation);
        signedIn.StatusCode.ShouldBe(HttpStatusCode.OK);
        await database.ExecuteAsync("DELETE FROM dbo.RefreshTokens WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@cupo.test')");
        await database.ExecuteAsync("DELETE FROM dbo.Users WHERE Email LIKE N'%@cupo.test'");
    }
}
