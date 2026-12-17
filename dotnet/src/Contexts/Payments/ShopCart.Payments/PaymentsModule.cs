using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Features;
using ShopCart.Payments.Features.CreateBankAccount;
using ShopCart.Payments.Features.CreatePaymentMethod;
using ShopCart.Payments.Features.DeactivatePaymentMethod;
using ShopCart.Payments.Features.ListBankAccounts;
using ShopCart.Payments.Features.ListPaymentMethods;
using ShopCart.Payments.Features.UpdateBankAccount;
using ShopCart.Payments.Features.UpdatePaymentMethod;
using ShopCart.Payments.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Payments;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class PaymentsModule
{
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
        services.AddScoped<BankAccountWriter>();
        services.AddScoped<IQueryHandler<ListBankAccountsQuery, IReadOnlyList<BankAccountResponse>>, ListBankAccountsHandler>();
        services.AddScoped<ICommandHandler<CreateBankAccountCommand, BankAccountIdResponse>, CreateBankAccountHandler>();
        services.AddScoped<ICommandHandler<UpdateBankAccountCommand, BankAccountIdResponse>, UpdateBankAccountHandler>();
        return services;
    }

    public static IEndpointRouteBuilder MapPayments(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("PaymentMethods")
            .MapGroup("/api/v{version:apiVersion}/admin/payment-methods")
            .HasApiVersion(new ApiVersion(1, 0));

        ListPaymentMethodsEndpoint.Map(administration);
        CreatePaymentMethodEndpoint.Map(administration, WriteRequests.Policy);
        UpdatePaymentMethodEndpoint.Map(administration, WriteRequests.Policy);
        DeactivatePaymentMethodEndpoint.Map(administration, WriteRequests.Policy);

        var bankAccounts = routes
            .NewVersionedApi("Payments")
            .MapGroup("/api/v{version:apiVersion}/admin/bank-accounts")
            .HasApiVersion(new ApiVersion(1, 0));

        ListBankAccountsEndpoint.Map(bankAccounts);
        CreateBankAccountEndpoint.Map(bankAccounts, WriteRequests.Policy);
        UpdateBankAccountEndpoint.Map(bankAccounts, WriteRequests.Policy);
        return routes;
    }
}
