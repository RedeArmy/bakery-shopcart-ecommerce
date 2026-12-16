using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Branches.Features.ListBranches;

internal static class ListBranchesEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/", async (IQueryHandler<ListBranchesQuery, IReadOnlyList<BranchResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListBranchesQuery(), cancellationToken)))
            .WithName("listBranches")
            .WithTags("Branches")
            .WithSummary("Active branches for pickup")
            .Produces<IReadOnlyList<BranchResponse>>();

    /// <summary>La misma lectura para la administración: incluye las desactivadas y solo la ve un administrador.</summary>
    public static void MapAdministration(RouteGroupBuilder group) =>
        group.MapGet("/", async (IQueryHandler<ListBranchesQuery, IReadOnlyList<BranchResponse>> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new ListBranchesQuery(IncludeInactive: true), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminListBranches")
            .WithTags("Branches")
            .WithSummary("All branches, including deactivated ones")
            .Produces<IReadOnlyList<BranchResponse>>();
}
