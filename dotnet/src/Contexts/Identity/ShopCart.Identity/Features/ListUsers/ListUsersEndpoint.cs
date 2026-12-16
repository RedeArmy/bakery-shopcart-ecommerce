using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Identity.Features.ListUsers;

internal static class ListUsersEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/users", async (
                HttpContext context,
                IQueryHandler<ListUsersQuery, PagedResult<UserAccountResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var (query, issues) = ListUsersRequest.Read(context.Request.Query);
                return query is null
                    ? ApiResults.ValidationFailed(context, issues)
                    : Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListUsers")
            .WithTags("Users")
            .WithSummary("Accounts")
            .Produces<PagedResult<UserAccountResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
