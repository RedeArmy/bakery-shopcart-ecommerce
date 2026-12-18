using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Identity.Domain;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Identity.Features.CurrentUser;

public sealed record CurrentUserQuery(int UserId);

/// <summary>El perfil de quien lleva el token; nulo si la cuenta ya no existe.</summary>
internal sealed class CurrentUserHandler(SessionStore store) : IQueryHandler<CurrentUserQuery, UserProfileResponse?>
{
    public async Task<UserProfileResponse?> HandleAsync(CurrentUserQuery query, CancellationToken cancellationToken) =>
        await store.FindProfileAsync(query.UserId, cancellationToken) is { } profile ? SessionIssuer.Profile(profile) : null;
}

internal static class CurrentUserEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/me", async (
                HttpContext context,
                IQueryHandler<CurrentUserQuery, UserProfileResponse?> handler,
                CancellationToken cancellationToken) =>
            {
                var profile = await handler.HandleAsync(new CurrentUserQuery(context.ActorId()), cancellationToken);
                return profile is null ? SessionHttp.Failed(context, SignInRules.ProfileNotFound) : Results.Ok(profile);
            })
            .RequireRoles(AccessRoles.Customer, AccessRoles.Operator, AccessRoles.Administrator)
            .WithName("getProfile")
            .WithTags("Authentication")
            .WithSummary("Own profile")
            .Produces<UserProfileResponse>()
            .Produces<ApiErrorBody>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
