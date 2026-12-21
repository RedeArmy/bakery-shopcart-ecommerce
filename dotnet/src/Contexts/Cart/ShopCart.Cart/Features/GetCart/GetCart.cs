using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.GetCart;

public sealed record GetCartQuery(CartOwner Owner);

internal sealed class GetCartHandler(CartReader reader, IClock clock) : IQueryHandler<GetCartQuery, CartResponse>
{
    public async Task<CartResponse> HandleAsync(GetCartQuery query, CancellationToken cancellationToken)
    {
        var header = await reader.FindAsync(query.Owner, cancellationToken);
        var cart = await reader.LoadAsync(header, cancellationToken);
        return CartView.Build(cart, clock.UtcNow.UtcDateTime);
    }
}

internal static class GetCartEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapGet("/cart", async (HttpContext context, IQueryHandler<GetCartQuery, CartResponse> handler, CancellationToken cancellationToken) =>
            {
                var (owner, failure) = CartView.OwnerOf(context);
                if (failure is not null)
                {
                    return failure;
                }

                // Quien todavía no tiene token ni cuenta no tiene carrito: no se toca la base
                return owner is null
                    ? Results.Json(CartView.Empty)
                    : Results.Json(await handler.HandleAsync(new GetCartQuery(owner), cancellationToken));
            })
            .AllowAnonymousButValidateTheToken()
            .RequireRateLimit(limit)
            .WithName("getCart")
            .WithTags("Cart")
            .WithSummary("Current cart with totals")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized);
}
