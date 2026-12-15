using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;

namespace ShopCart.Platform.Features.GetServiceInfo;

internal static class GetServiceInfoEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/info", async (IQueryHandler<GetServiceInfoQuery, ServiceInfoResponse> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new GetServiceInfoQuery(), cancellationToken)))
            .WithName("GetServiceInfo")
            .WithSummary("Identifies the running service and its runtime.")
            .Produces<ServiceInfoResponse>();
}
