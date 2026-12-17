using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Branches.Features;
using ShopCart.Branches.Features.CreateBranch;
using ShopCart.Branches.Features.DeactivateBranch;
using ShopCart.Branches.Features.ListBranches;
using ShopCart.Branches.Features.UpdateBranch;
using ShopCart.Branches.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Branches;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class BranchesModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso para que un servicio sin base de datos arranque; la cuenta de la aplicación lee las tablas del contexto y escribe las sucursales.</param>
    public static IServiceCollection AddBranches(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        // Contexto por solicitud, sin seguimiento por defecto: las escrituras lo piden al bloquear la fila
        services.AddDbContext<BranchesDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddScoped<BranchWriter>();
        services.AddScoped<ICommandHandler<CreateBranchCommand, BranchIdResponse>, CreateBranchHandler>();
        services.AddScoped<ICommandHandler<UpdateBranchCommand, BranchIdResponse>, UpdateBranchHandler>();
        services.AddScoped<ICommandHandler<DeactivateBranchCommand, BranchStateResponse>, DeactivateBranchHandler>();
        return services.AddScoped<IQueryHandler<ListBranchesQuery, IReadOnlyList<BranchResponse>>, ListBranchesHandler>();
    }

    public static IEndpointRouteBuilder MapBranches(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .NewVersionedApi("Branches")
            .MapGroup("/api/v{version:apiVersion}/branches")
            .HasApiVersion(new ApiVersion(1, 0));

        ListBranchesEndpoint.Map(group);

        var administration = routes
            .NewVersionedApi("Branches")
            .MapGroup("/api/v{version:apiVersion}/admin/branches")
            .HasApiVersion(new ApiVersion(1, 0));
        ListBranchesEndpoint.MapAdministration(administration);
        CreateBranchEndpoint.Map(administration, WriteRequests.Policy);
        UpdateBranchEndpoint.Map(administration, WriteRequests.Policy);
        DeactivateBranchEndpoint.Map(administration, WriteRequests.Policy);
        return routes;
    }
}
