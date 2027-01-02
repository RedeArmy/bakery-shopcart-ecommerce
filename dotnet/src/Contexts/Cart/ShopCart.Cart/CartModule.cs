using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Cart.Domain;
using ShopCart.Cart.Features;
using ShopCart.Cart.Features.ApplyCoupon;
using ShopCart.Cart.Features.ClosedDates;
using ShopCart.Cart.Features.GetCart;
using ShopCart.Cart.Features.GetPaymentMethods;
using ShopCart.Cart.Features.MergeCart;
using ShopCart.Cart.Features.PlaceOrder;
using ShopCart.Cart.Features.RemoveCoupon;
using ShopCart.Cart.Features.RemoveItem;
using ShopCart.Cart.Features.SetItem;
using ShopCart.Cart.Features.ShopSettings;
using ShopCart.Cart.Features.StartCheckout;
using ShopCart.Cart.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Cart;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class CartModule
{
    /// <summary>Los carritos de cuenta y de visitante comparten límite: 60 por minuto, por cuenta o por token del visitante.</summary>
    public static readonly RateLimitPolicy Policy = new("cart", 60, TimeSpan.FromMinutes(1), PerAccount: true, VisitorHeader: CartView.TokenHeader);

    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso.</param>
    public static IServiceCollection AddCart(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<CartDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        return services
            .AddSingleton<AbandonedReservationExpiry>()
            .AddHostedService(provider => provider.GetRequiredService<AbandonedReservationExpiry>())
            .AddSingleton<CartRetentionPurge>()
            .AddHostedService(provider => provider.GetRequiredService<CartRetentionPurge>())
            .AddScoped<CartReader>()
            .AddScoped<CartWriter>()
            .AddScoped<CartLinesWriter>()
            .AddScoped<ReservationWriter>()
            .AddScoped<CheckoutReader>()
            .AddScoped<IQueryHandler<GetShopSettingsQuery, ShopSettingsResponse>, GetShopSettingsHandler>()
            .AddScoped<ICommandHandler<UpdateShopSettingsCommand, ShopSettingsResponse>, UpdateShopSettingsHandler>()
            .AddScoped<IQueryHandler<ListClosedDatesQuery, ClosedDatesResponse>, ListClosedDatesHandler>()
            .AddScoped<ICommandHandler<CloseDateCommand, ClosedDatesResponse>, CloseDateHandler>()
            .AddScoped<ICommandHandler<ReopenDateCommand, ClosedDatesResponse>, ReopenDateHandler>()
            .AddScoped<OrderPlacer>()
            .AddScoped<CashOrderCap>()
            .AddSingleton<IPaymentKindRule, CardKindRule>()
            .AddSingleton<IPaymentKindRule, DepositKindRule>()
            .AddSingleton<IPaymentKindRule, CashKindRule>()
            .AddSingleton<PaymentKindRules>()
            .AddScoped<ICommandHandler<PlaceOrderCommand, CreatedOrderResponse>, PlaceOrderHandler>()
            .AddScoped<IQueryHandler<GetPaymentMethodsQuery, PaymentMethodsViewResponse>, GetPaymentMethodsHandler>()
            .AddScoped<ICommandHandler<StartCheckoutCommand, CheckoutStartedResponse>, StartCheckoutHandler>()
            .AddScoped<IQueryHandler<GetCartQuery, CartResponse>, GetCartHandler>()
            .AddScoped<ICommandHandler<ApplyCouponCommand, CartResponse>, ApplyCouponHandler>()
            .AddScoped<ICommandHandler<RemoveCouponCommand, CartResponse>, RemoveCouponHandler>()
            .AddScoped<ICommandHandler<SetItemCommand, CartResponse>, SetItemHandler>()
            .AddScoped<ICommandHandler<RemoveItemCommand, CartResponse>, RemoveItemHandler>()
            .AddScoped<ICommandHandler<MergeCartCommand, CartResponse>, MergeCartHandler>();
    }

    public static IEndpointRouteBuilder MapCart(this IEndpointRouteBuilder routes)
    {
        var cart = routes
            .NewVersionedApi("Cart")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0));
        GetCartEndpoint.Map(cart, Policy);
        ShopSettingsEndpoints.Map(routes
            .NewVersionedApi("Settings")
            .MapGroup("/api/v{version:apiVersion}/admin/shop-settings")
            .HasApiVersion(new ApiVersion(1, 0)));
        ClosedDatesEndpoints.Map(routes
            .NewVersionedApi("Settings")
            .MapGroup("/api/v{version:apiVersion}/admin/closed-dates")
            .HasApiVersion(new ApiVersion(1, 0)));
        ApplyCouponEndpoint.Map(cart, Policy);
        RemoveCouponEndpoint.Map(cart, Policy);
        SetItemEndpoint.Map(cart, Policy, CartCreationCap.LimitOf(routes.ServiceProvider.GetRequiredService<IConfiguration>()));
        RemoveItemEndpoint.Map(cart, Policy);
        MergeCartEndpoint.Map(cart, Policy);
        StartCheckoutEndpoint.Map(cart);
        GetPaymentMethodsEndpoint.Map(cart);
        // Un valor ilegible del tope impide arrancar, en vez de fallar en el primer pedido en efectivo
        _ = CashOrderCap.LimitOf(routes.ServiceProvider.GetRequiredService<IConfiguration>());
        PlaceOrderEndpoint.Map(cart);
        return routes;
    }
}
