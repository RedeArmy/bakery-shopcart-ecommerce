using System.Diagnostics.Metrics;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using ShopCart.WebKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El tope de carritos de visitante que una dirección puede abrir por hora.</summary>
[Trait("Category", "Database")]
public sealed class CartCreationCapTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    [Fact]
    public async Task A_new_visitor_over_the_cap_is_refused_and_counted()
    {
        using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("CART_CREATIONS_PER_HOUR", "2"));
        using var client = host.CreateClient();
        var refused = 0L;
        using var listener = Listen(value => Interlocked.Add(ref refused, value));

        // La variante no existe: no se abre ningún carrito, pero cada intento de un visitante sin carrito cuenta
        ((int)await SetItemAsync(client, Guid.NewGuid())).ShouldBe(404);
        ((int)await SetItemAsync(client, Guid.NewGuid())).ShouldBe(404);
        ((int)await SetItemAsync(client, Guid.NewGuid())).ShouldBe(429);

        refused.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task A_refusal_is_not_kept_as_the_answer_of_the_idempotency_key()
    {
        using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("CART_CREATIONS_PER_HOUR", "1"));
        using var client = host.CreateClient();
        var visitor = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        ((int)await SetItemAsync(client, Guid.NewGuid())).ShouldBe(404);

        ((int)await SetItemAsync(client, visitor, key)).ShouldBe(429);

        var stored = await database.QueryAsync($"SELECT COUNT(*) AS N FROM dbo.IdempotentRequests WHERE IdempotencyKey = N'{key}'");
        stored[0]["N"].ShouldBe(0);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("many")]
    public void A_cap_that_is_not_a_number_in_range_stops_the_start(string configured)
    {
        using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("CART_CREATIONS_PER_HOUR", configured));

        Should.Throw<InvalidOperationException>(() => host.CreateClient()).Message.ShouldContain("CART_CREATIONS_PER_HOUR");
    }

    private static MeterListener Listen(Action<long> refused)
    {
        var listener = new MeterListener
        {
            InstrumentPublished = (instrument, subscriber) =>
            {
                if (instrument.Meter.Name == ShopCartMetrics.MeterName && instrument.Name == "shopcart.cart.refused")
                {
                    subscriber.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => refused(value));
        listener.Start();
        return listener;
    }

    private static async Task<System.Net.HttpStatusCode> SetItemAsync(HttpClient client, Guid visitor, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri("/api/v1/cart/items/999999", UriKind.Relative))
        {
            Content = new StringContent("""{"quantity":1}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Cart-Token", visitor.ToString());
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
