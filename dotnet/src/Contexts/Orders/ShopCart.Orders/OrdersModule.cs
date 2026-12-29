using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Orders.Features;
using ShopCart.Orders.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Orders;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class OrdersModule
{
    /// <summary>El rastreo es público: 10 por minuto por dirección, el límite que aplicaba Express (ADR-0030).</summary>
    internal static readonly RateLimitPolicy TrackingPolicy = new("order-tracking", 10, TimeSpan.FromMinutes(1), Shared: true);

    public static IServiceCollection AddOrders(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<OrdersDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddDbContext<OrderWritesDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddScoped<OrderWriter>()
            .AddScoped<ICommandHandler<CancelOrderCommand, bool>, CancelOrderHandler>()
            .AddScoped<ICommandHandler<ChangeOrderStatusCommand, bool>, ChangeOrderStatusHandler>()
            .AddScoped<ICommandHandler<RegisterReturnCommand, ReturnRegisteredResponse>, RegisterReturnHandler>()
            .AddScoped<IQueryHandler<ListOrdersQuery, PagedResult<OrderSummaryResponse>>, ListOrdersHandler>()
            .AddScoped<IQueryHandler<GetOrderQuery, OrderDetailResponse?>, GetOrderHandler>()
            .AddScoped<IQueryHandler<TrackOrderQuery, OrderTrackingResponse?>, TrackOrderHandler>();
    }

    public static IEndpointRouteBuilder MapOrders(this IEndpointRouteBuilder routes)
    {
        var orders = routes
            .NewVersionedApi("Orders")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0));

        TrackOrderEndpoint.Map(orders, TrackingPolicy);
        ListOrdersEndpoint.Map(orders);
        GetOrderEndpoint.Map(orders);
        CancelOrderEndpoint.Map(orders);
        ChangeOrderStatusEndpoint.Map(orders);
        RegisterReturnEndpoint.Map(orders);
        return routes;
    }
}
