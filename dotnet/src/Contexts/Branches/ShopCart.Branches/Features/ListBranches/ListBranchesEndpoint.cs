using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;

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
}
