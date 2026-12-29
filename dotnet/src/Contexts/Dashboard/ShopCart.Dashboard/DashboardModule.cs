using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Features.ExportReport;
using ShopCart.Dashboard.Features.GetSalesByCategory;
using ShopCart.Dashboard.Features.GetSalesByPeriod;
using ShopCart.Dashboard.Features.GetSummary;
using ShopCart.Dashboard.Features.GetTopProducts;
using ShopCart.Dashboard.Features.ListAbandonedCarts;
using ShopCart.Dashboard.Infrastructure;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Dashboard;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class DashboardModule
{
    /// <summary>Los reportes del panel: 30 por minuto por cuenta, el límite que antes aplicaba Express (docs/api/conventions.md).</summary>
    internal static readonly RateLimitPolicy ReadPolicy = new("dashboard", 30, TimeSpan.FromMinutes(1), PerAccount: true);

    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; la cuenta de la aplicación solo lee las columnas que los reportes usan (V0023).</param>
    public static IServiceCollection AddDashboard(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<DashboardDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddScoped<IQueryHandler<ExportReportQuery, Report>, ExportReportHandler>()
            .AddScoped<IQueryHandler<GetSummaryQuery, SummaryResponse>, GetSummaryHandler>()
            .AddScoped<IQueryHandler<GetSalesByPeriodQuery, IReadOnlyList<SalesPointResponse>>, GetSalesByPeriodHandler>()
            .AddScoped<IQueryHandler<GetSalesByCategoryQuery, IReadOnlyList<CategorySalesResponse>>, GetSalesByCategoryHandler>()
            .AddScoped<IQueryHandler<GetTopProductsQuery, IReadOnlyList<TopProductResponse>>, GetTopProductsHandler>()
            .AddScoped<IQueryHandler<ListAbandonedCartsQuery, PagedResult<AbandonedCartResponse>>, ListAbandonedCartsHandler>();
    }

    public static IEndpointRouteBuilder MapDashboard(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Dashboard")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0))
            .RequireRateLimit(ReadPolicy);

        GetSummaryEndpoint.Map(administration);
        GetSalesByPeriodEndpoint.Map(administration);
        GetSalesByCategoryEndpoint.Map(administration);
        GetTopProductsEndpoint.Map(administration);
        ListAbandonedCartsEndpoint.Map(administration);
        ExportReportEndpoint.Map(administration);
        return routes;
    }
}
