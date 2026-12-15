using System.Runtime.InteropServices;
using ShopCart.Platform.Domain;
using ShopCart.SharedKernel;

namespace ShopCart.Platform.Features.GetServiceInfo;

internal sealed class GetServiceInfoHandler(ServiceIdentity identity, IClock clock)
    : IQueryHandler<GetServiceInfoQuery, ServiceInfoResponse>
{
    public Task<ServiceInfoResponse> HandleAsync(GetServiceInfoQuery query, CancellationToken cancellationToken) =>
        Task.FromResult(new ServiceInfoResponse(
            identity.Name,
            identity.Version,
            RuntimeInformation.FrameworkDescription,
            clock.UtcNow));
}
