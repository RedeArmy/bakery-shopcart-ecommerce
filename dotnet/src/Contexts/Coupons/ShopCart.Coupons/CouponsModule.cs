using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Coupons.Features;
using ShopCart.Coupons.Features.CreateCoupon;
using ShopCart.Coupons.Features.DeactivateCoupon;
using ShopCart.Coupons.Features.DeleteCoupon;
using ShopCart.Coupons.Features.ListCoupons;
using ShopCart.Coupons.Features.ReactivateCoupon;
using ShopCart.Coupons.Features.UpdateCoupon;
using ShopCart.Coupons.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Coupons;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class CouponsModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso.</param>
    public static IServiceCollection AddCoupons(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<CouponsDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddScoped<CouponWriter>()
            .AddScoped<ICommandHandler<CreateCouponCommand, CouponIdResponse>, CreateCouponHandler>()
            .AddScoped<ICommandHandler<UpdateCouponCommand, CouponIdResponse>, UpdateCouponHandler>()
            .AddScoped<ICommandHandler<DeactivateCouponCommand, CouponStateResponse>, DeactivateCouponHandler>()
            .AddScoped<ICommandHandler<ReactivateCouponCommand, CouponStateResponse>, ReactivateCouponHandler>()
            .AddScoped<ICommandHandler<DeleteCouponCommand, CouponDeletedResponse>, DeleteCouponHandler>()
            .AddScoped<IQueryHandler<ListCouponsQuery, PagedResult<CouponResponse>>, ListCouponsHandler>();
    }

    public static IEndpointRouteBuilder MapCoupons(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Coupons")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0));
        ListCouponsEndpoint.Map(administration);
        CreateCouponEndpoint.Map(administration, WriteRequests.Policy);
        UpdateCouponEndpoint.Map(administration, WriteRequests.Policy);
        DeactivateCouponEndpoint.Map(administration, WriteRequests.Policy);
        ReactivateCouponEndpoint.Map(administration, WriteRequests.Policy);
        DeleteCouponEndpoint.Map(administration, WriteRequests.Policy);
        return routes;
    }
}
