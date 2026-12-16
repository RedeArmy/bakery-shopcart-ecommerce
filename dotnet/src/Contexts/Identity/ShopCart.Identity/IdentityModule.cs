using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Identity.Features.ListUsers;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Identity;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class IdentityModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; la cuenta de la aplicación solo lee las columnas de <c>Users</c> que V0022 le concede.</param>
    public static IServiceCollection AddIdentity(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<IdentityDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services.AddScoped<IQueryHandler<ListUsersQuery, PagedResult<UserAccountResponse>>, ListUsersHandler>();
    }

    public static IEndpointRouteBuilder MapIdentity(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Users")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0));

        ListUsersEndpoint.Map(administration);
        return routes;
    }
}
