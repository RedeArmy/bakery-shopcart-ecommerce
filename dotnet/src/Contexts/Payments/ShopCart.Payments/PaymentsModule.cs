using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Features;
using ShopCart.Payments.Features.CreatePaymentMethod;
using ShopCart.Payments.Features.DeactivatePaymentMethod;
using ShopCart.Payments.Features.ListPaymentMethods;
using ShopCart.Payments.Features.UpdatePaymentMethod;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Payments;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class PaymentsModule
{
    // La política de escrituras autenticadas de docs/api/conventions.md
    private static readonly RateLimitPolicy WritePolicy = new("write", 60, TimeSpan.FromMinutes(1), PerAccount: true);

    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso.</param>
    public static IServiceCollection AddPayments(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<PaymentsDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddScoped<PaymentMethodWriter>();
        services.AddScoped<IQueryHandler<ListPaymentMethodsQuery, IReadOnlyList<PaymentMethodResponse>>, ListPaymentMethodsHandler>();
        services.AddScoped<ICommandHandler<CreatePaymentMethodCommand, PaymentMethodIdResponse>, CreatePaymentMethodHandler>();
        services.AddScoped<ICommandHandler<UpdatePaymentMethodCommand, PaymentMethodIdResponse>, UpdatePaymentMethodHandler>();
        services.AddScoped<ICommandHandler<DeactivatePaymentMethodCommand, PaymentMethodStateResponse>, DeactivatePaymentMethodHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapPayments(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("PaymentMethods")
            .MapGroup("/api/v{version:apiVersion}/admin/payment-methods")
            .HasApiVersion(new ApiVersion(1, 0));

        ListPaymentMethodsEndpoint.Map(administration);
        CreatePaymentMethodEndpoint.Map(administration, WritePolicy);
        UpdatePaymentMethodEndpoint.Map(administration, WritePolicy);
        DeactivatePaymentMethodEndpoint.Map(administration, WritePolicy);
        return routes;
    }
}
