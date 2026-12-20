using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Inventory.Features;
using ShopCart.Inventory.Features.AdjustStock;
using ShopCart.Inventory.Features.GetLedger;
using ShopCart.Inventory.Features.RegisterEntry;
using ShopCart.Inventory.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Inventory;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class InventoryModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso.</param>
    public static IServiceCollection AddInventory(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<InventoryDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddScoped<StockWriter>()
            .AddScoped<ICommandHandler<RegisterEntryCommand, MovementResponse>, RegisterEntryHandler>()
            .AddScoped<ICommandHandler<AdjustStockCommand, MovementResponse>, AdjustStockHandler>()
            .AddScoped<IQueryHandler<GetLedgerQuery, Result<PagedResult<LedgerEntryResponse>>>, GetLedgerHandler>();
    }

    public static IEndpointRouteBuilder MapInventory(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Inventory")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0));
        GetLedgerEndpoint.Map(administration);
        RegisterEntryEndpoint.Map(administration, WriteRequests.Policy);
        AdjustStockEndpoint.Map(administration, WriteRequests.Policy);
        return routes;
    }
}
