using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Platform.Features.GetServiceInfo;
using ShopCart.Platform.Features.ReportClientError;
using ShopCart.Platform.Features.ReportCspViolation;
using ShopCart.SharedKernel;

namespace ShopCart.Platform;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class PlatformModule
{
    public static IServiceCollection AddPlatform(this IServiceCollection services) =>
        services.AddScoped<IQueryHandler<GetServiceInfoQuery, ServiceInfoResponse>, GetServiceInfoHandler>();

    public static IEndpointRouteBuilder MapPlatform(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .NewVersionedApi("Platform")
            .MapGroup("/api/v{version:apiVersion}/platform")
            .HasApiVersion(new ApiVersion(1, 0));

        GetServiceInfoEndpoint.Map(group);
        ReportCspViolationEndpoint.Map(group);
        ReportClientErrorEndpoint.Map(group);
        return routes;
    }
}
