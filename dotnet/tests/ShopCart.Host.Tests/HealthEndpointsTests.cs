using System.Net;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>«live» responde sin tocar la base; «ready» solo responde 200 si la base contesta, y nunca cuenta lo que falla.</summary>
[Trait("Category", "Database")]
public sealed class HealthEndpointsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    // Nadie escucha en el puerto 1: la conexión se rechaza al instante, sin esperar el tiempo de la sonda
    private const string DeadDatabase = "Server=127.0.0.1,1;Database=ShopCart;User Id=x;Password=x;Connect Timeout=1;TrustServerCertificate=true";

    [Fact]
    public async Task Ready_answers_200_when_the_database_answers()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("ok");
    }

    [Fact]
    public async Task Ready_answers_503_without_details_when_the_database_does_not_answer_but_live_stays_up()
    {
        await using var factory = new DatabaseApiFactory(DeadDatabase);
        using var client = factory.CreateClient();

        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        ready.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("unavailable");
        live.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
