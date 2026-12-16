using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Catalogue.Features.GetProduct;
using ShopCart.Catalogue.Features.ListCategories;
using ShopCart.Catalogue.Features.SearchProducts;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;

namespace ShopCart.Catalogue;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class CatalogueModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; la cuenta de la aplicación solo lee las tablas del catálogo.</param>
    public static IServiceCollection AddCatalogue(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<CatalogueDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddScoped<IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryNodeResponse>>, ListCategoriesHandler>()
            .AddScoped<IQueryHandler<GetProductQuery, Result<ProductDetailResponse>>, GetProductHandler>()
            .AddScoped<IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>>, SearchProductsHandler>();
    }

    public static IEndpointRouteBuilder MapCatalogue(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .NewVersionedApi("Catalogue")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0));

        ListCategoriesEndpoint.Map(group);
        GetProductEndpoint.Map(group);
        SearchProductsEndpoint.Map(group);
        return routes;
    }
}
