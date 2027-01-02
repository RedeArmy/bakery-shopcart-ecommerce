using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Catalogue.Features;
using ShopCart.Catalogue.Features.AdminListCategories;
using ShopCart.Catalogue.Features.ChangeVariantPrice;
using ShopCart.Catalogue.Features.CreateCategory;
using ShopCart.Catalogue.Features.CreateProduct;
using ShopCart.Catalogue.Features.CreateVariant;
using ShopCart.Catalogue.Features.DeactivateCategory;
using ShopCart.Catalogue.Features.DeactivateProduct;
using ShopCart.Catalogue.Features.GetProduct;
using ShopCart.Catalogue.Features.ListCategories;
using ShopCart.Catalogue.Features.ProductPhotos;
using ShopCart.Catalogue.Features.SearchProducts;
using ShopCart.Catalogue.Features.Sitemap;
using ShopCart.Catalogue.Features.UpdateCategory;
using ShopCart.Catalogue.Features.UpdateProduct;
using ShopCart.Catalogue.Features.UpdateVariant;
using ShopCart.Catalogue.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Catalogue;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class CatalogueModule
{
    /// <summary>Lecturas públicas del catálogo: 120 por minuto por IP, la política que antes aplicaba Express.</summary>
    internal static readonly RateLimitPolicy ReadPolicy = new("catalogue", 120, TimeSpan.FromMinutes(1));

    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; la cuenta de la aplicación lee y escribe el catálogo.</param>
    public static IServiceCollection AddCatalogue(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<CatalogueDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddSingleton(provider => ImageStorage.From(provider.GetRequiredService<IConfiguration>()));
        services.AddScoped<ProductPhotoService>();
        services.AddSingleton<CatalogueCache>();
        services
            .AddScoped<CategoryWriter>()
            .AddScoped<ICommandHandler<CreateCategoryCommand, CategoryIdResponse>, CreateCategoryHandler>()
            .AddScoped<ICommandHandler<UpdateCategoryCommand, CategoryIdResponse>, UpdateCategoryHandler>()
            .AddScoped<ICommandHandler<DeactivateCategoryCommand, CategoryStateResponse>, DeactivateCategoryHandler>();
        services
            .AddScoped<ProductWriter>()
            .AddScoped<ICommandHandler<CreateProductCommand, ProductIdResponse>, CreateProductHandler>()
            .AddScoped<ICommandHandler<UpdateProductCommand, ProductIdResponse>, UpdateProductHandler>()
            .AddScoped<ICommandHandler<DeactivateProductCommand, ProductStateResponse>, DeactivateProductHandler>();
        services
            .AddScoped<VariantWriter>()
            .AddScoped<ICommandHandler<CreateVariantCommand, VariantIdResponse>, CreateVariantHandler>()
            .AddScoped<ICommandHandler<UpdateVariantCommand, VariantIdResponse>, UpdateVariantHandler>()
            .AddScoped<ICommandHandler<ChangeVariantPriceCommand, int>, ChangeVariantPriceHandler>();
        return services
            .AddScoped<IQueryHandler<ListCategoriesQuery, IReadOnlyList<CategoryNodeResponse>>, ListCategoriesHandler>()
            .AddScoped<IQueryHandler<AdminListCategoriesQuery, IReadOnlyList<CategoryResponse>>, AdminListCategoriesHandler>()
            .AddScoped<IQueryHandler<GetProductQuery, Result<ProductDetailResponse>>, GetProductHandler>()
            .AddScoped<IQueryHandler<SearchProductsQuery, PagedResult<ProductSummaryResponse>>, SearchProductsHandler>();
    }

    public static IEndpointRouteBuilder MapCatalogue(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .NewVersionedApi("Catalogue")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0))
            .RequireRateLimit(ReadPolicy);

        // Las lecturas que hace cada visita se guardan unos segundos (FD-07); el tope por dirección se aplica antes
        var reads = group.MapGroup(string.Empty).AddEndpointFilter<CatalogueCacheFilter>();
        ListCategoriesEndpoint.Map(reads);
        GetProductEndpoint.Map(reads);
        SearchProductsEndpoint.Map(reads);
        SitemapEndpoint.Map(reads);

        // La administración: solo un administrador, y sin la política de lectura pública (el borde ya pone el tope grueso)
        var administration = routes
            .NewVersionedApi("Catalogue")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0));
        // Un cambio hecho desde el panel se ve en la tienda sin esperar a que caduque lo guardado
        administration.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
            {
                context.HttpContext.RequestServices.GetRequiredService<CatalogueCache>().Clear();
            }

            return result;
        });
        AdminListCategoriesEndpoint.Map(administration);
        SearchProductsEndpoint.MapAdministration(administration);
        GetProductEndpoint.MapAdministration(administration);
        CreateCategoryEndpoint.Map(administration, WriteRequests.Policy);
        UpdateCategoryEndpoint.Map(administration, WriteRequests.Policy);
        DeactivateCategoryEndpoint.Map(administration, WriteRequests.Policy);
        CreateProductEndpoint.Map(administration, WriteRequests.Policy);
        UpdateProductEndpoint.Map(administration, WriteRequests.Policy);
        DeactivateProductEndpoint.Map(administration, WriteRequests.Policy);
        CreateVariantEndpoint.Map(administration, WriteRequests.Policy);
        UpdateVariantEndpoint.Map(administration, WriteRequests.Policy);
        ChangeVariantPriceEndpoint.Map(administration, WriteRequests.Policy);
        ProductPhotoEndpoints.MapAdministration(administration, WriteRequests.Policy);
        ProductPhotoEndpoints.MapVideoAdministration(administration, WriteRequests.Policy);

        // Las fotos van fuera del tope de lectura del catálogo: una vitrina pide muchas a la vez y el navegador las guarda
        ProductPhotoEndpoints.MapPublic(routes
            .NewVersionedApi("Catalogue")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0)));
        // Se crea al arrancar: un almacén a medio configurar debe impedirlo
        _ = routes.ServiceProvider.GetRequiredService<IImageStore>();
        return routes;
    }
}
