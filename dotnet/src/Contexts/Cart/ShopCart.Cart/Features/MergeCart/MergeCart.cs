using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart.Features.MergeCart;

public sealed record MergeCartCommand(int UserId, Guid GuestToken);

internal sealed class MergeCartHandler(CartLinesWriter writer, CartReader reader, IClock clock) : ICommandHandler<MergeCartCommand, CartResponse>
{
    public async Task<Result<CartResponse>> HandleAsync(MergeCartCommand command, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        await writer.MergeAsync(command.UserId, command.GuestToken, now, cancellationToken);
        var header = await reader.FindAsync(new CartOwner.Account(command.UserId), cancellationToken);
        return Result.Success(CartView.Build(await reader.LoadAsync(header, cancellationToken), now));
    }
}

internal static class MergeCartEndpoint
{
    public static void Map(RouteGroupBuilder group, RateLimitPolicy limit) =>
        group.MapPost("/cart/merge", async (
                HttpContext context,
                ICommandHandler<MergeCartCommand, CartResponse> handler,
                CancellationToken cancellationToken) =>
            {
                var body = await BodyReader.ReadAsync(context.Request, cancellationToken);
                if (body is null)
                {
                    return ApiResults.InvalidJson(context);
                }

                var text = body.RequiredText("guestToken", 36);
                var valid = Guid.TryParseExact(text, "D", out var token);
                if (body.Issues.Count == 0 && !valid)
                {
                    body.Fail("guestToken", "guestToken must be a UUID");
                }

                if (body.Issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, body.Issues);
                }

                var result = await handler.HandleAsync(new MergeCartCommand(context.ActorId(), token), cancellationToken);
                return Results.Json(result.Value);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .RequireRateLimit(limit)
            .WithName("mergeCart")
            .WithTags("Cart")
            .WithSummary("Merge the visitor cart into the account cart")
            .Produces<CartResponse>(StatusCodes.Status200OK)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
