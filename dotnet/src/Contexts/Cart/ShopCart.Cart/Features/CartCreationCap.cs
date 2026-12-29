using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features;

/// <summary>
/// Tope de carritos de visitante que una dirección puede abrir por hora (<c>CART_CREATIONS_PER_HOUR</c>), compartido por las réplicas.
/// El token lo elige el cliente, así que sin esto cada uno nuevo deja una fila. Cuenta las solicitudes de un visitante sin carrito, que
/// son las que pueden abrir uno; con carrito, o con sesión, no cuenta.
/// </summary>
internal static class CartCreationCap
{
    private const int Fallback = 60;
    private const int Maximum = 10_000;

    public static int LimitOf(IConfiguration settings)
    {
        var configured = settings["CART_CREATIONS_PER_HOUR"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            return Fallback;
        }

        return int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value is >= 1 and <= Maximum
            ? value
            : throw new InvalidOperationException($"CART_CREATIONS_PER_HOUR must be a whole number from 1 to {Maximum}.");
    }

    /// <summary>Va como filtro, antes de la idempotencia: un rechazo no debe quedar guardado como respuesta de la llave.</summary>
    public static TBuilder CapCartCreation<TBuilder>(this TBuilder builder, int limit)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
        {
            var context = invocation.HttpContext;
            var cancel = context.RequestAborted;
            if (CartView.OwnerOf(context).Owner is not CartOwner.Visitor visitor
                || await context.RequestServices.GetRequiredService<CartReader>().FindAsync(visitor, cancel) is not null)
            {
                return await next(invocation);
            }

            var now = context.RequestServices.GetRequiredService<IClock>().UtcNow;
            var hit = await context.RequestServices.GetRequiredService<ISharedRateLimitStore>().HitAsync(
                $"cart-creation:ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}", TimeSpan.FromHours(1), now, cancel);
            if (hit.Count <= limit)
            {
                return await next(invocation);
            }

            ShopCartMetrics.RefusedCarts.Add(1);
            context.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling((hit.ResetAt - now).TotalSeconds)).ToString(CultureInfo.InvariantCulture);
            return ApiResults.TooManyRequests(context);
        });
}
