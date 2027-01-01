using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Payments.Features;
using ShopCart.Payments.Features.ApproveDeposit;
using ShopCart.Payments.Features.ConfirmCashPayment;
using ShopCart.Payments.Features.CreateBankAccount;
using ShopCart.Payments.Features.CreateCardCheckout;
using ShopCart.Payments.Features.CreateDepositAttempt;
using ShopCart.Payments.Features.CreatePaymentMethod;
using ShopCart.Payments.Features.DeactivatePaymentMethod;
using ShopCart.Payments.Features.DownloadProof;
using ShopCart.Payments.Features.GetOrderPayments;
using ShopCart.Payments.Features.ListActiveBankAccounts;
using ShopCart.Payments.Features.ListBankAccounts;
using ShopCart.Payments.Features.ListCashPayments;
using ShopCart.Payments.Features.ListDeposits;
using ShopCart.Payments.Features.ListPaymentMethods;
using ShopCart.Payments.Features.ListRefunds;
using ShopCart.Payments.Features.MarkRefund;
using ShopCart.Payments.Features.ReceiveCardWebhook;
using ShopCart.Payments.Features.RejectDeposit;
using ShopCart.Payments.Features.UpdateBankAccount;
using ShopCart.Payments.Features.UpdatePaymentMethod;
using ShopCart.Payments.Features.UploadProof;
using ShopCart.Payments.Features.VerifyCardPayment;
using ShopCart.Payments.Infrastructure;
using ShopCart.Payments.Infrastructure.Cards;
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
        services.AddDbContext<PaymentReadsDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddScoped<IQueryHandler<ListActiveBankAccountsQuery, IReadOnlyList<BankAccountResponse>>, ListActiveBankAccountsHandler>();
        services.AddScoped<IQueryHandler<GetOrderPaymentsQuery, IReadOnlyList<OrderPaymentResponse>?>, GetOrderPaymentsHandler>();
        services.AddScoped<IQueryHandler<ListDepositsQuery, PagedResult<DepositQueueItemResponse>>, ListDepositsHandler>();
        services.AddScoped<IQueryHandler<ListCashPaymentsQuery, PagedResult<CashQueueItemResponse>>, ListCashPaymentsHandler>();
        services.AddScoped<IQueryHandler<ListRefundsQuery, IReadOnlyList<RefundResponse>>, ListRefundsHandler>();
        services.AddSingleton(provider => CardSettings.From(provider.GetRequiredService<IConfiguration>()));
        services.AddSingleton<ICardAvailability>(provider => provider.GetRequiredService<CardSettings>());
        // Sin seguir redirecciones: la cabecera con la llave no debe acabar en otra dirección
        services.AddHttpClient(CardSettings.Recurrente, client => client.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddKeyedTransient<ICardGateway>(CardSettings.Recurrente, (provider, _) => new RecurrenteGateway(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient(CardSettings.Recurrente), provider.GetRequiredService<CardSettings>()));
        services.AddKeyedSingleton<ICardGateway, SimulatorGateway>(CardSettings.Simulator);
        services.AddScoped<CardCheckoutWriter>();
        services.AddKeyedSingleton<ICardWebhook, RecurrenteWebhook>(CardSettings.Recurrente);
        services.AddScoped<CardEventWriter>();
        services.AddScoped<RefundWriter>();
        services.AddScoped<ICommandHandler<MarkRefundCommand, MarkedRefundResponse>, MarkRefundHandler>();
        services.AddScoped<CardPaymentCheck>();
        services.AddScoped<ICommandHandler<VerifyCardPaymentCommand, CardVerificationResponse>, VerifyCardPaymentHandler>();
        services.AddSingleton<CardReconciliation>();
        services.AddHostedService(provider => provider.GetRequiredService<CardReconciliation>());
        services.AddScoped<ICommandHandler<CreateCardCheckoutCommand, CardCheckoutResponse>, CreateCardCheckoutHandler>();
        services.AddSingleton(provider => ProofStorage.From(provider.GetRequiredService<IConfiguration>()));
        services.AddScoped<DepositWriter>();
        services.AddScoped<ICommandHandler<CreateDepositAttemptCommand, DepositAttemptResponse>, CreateDepositAttemptHandler>();
        services.AddScoped<ICommandHandler<UploadProofCommand, ProofStoredResponse>, UploadProofHandler>();
        services.AddScoped<IQueryHandler<DownloadProofQuery, ProofFileResponse?>, DownloadProofHandler>();
        services.AddSingleton<UnpaidOrderExpiry>();
        services.AddHostedService(provider => provider.GetRequiredService<UnpaidOrderExpiry>());
        services.AddSingleton<WebhookPurge>();
        services.AddHostedService(provider => provider.GetRequiredService<WebhookPurge>());
        services.AddSingleton<OrphanProofSweep>();
        services.AddHostedService(provider => provider.GetRequiredService<OrphanProofSweep>());
        services.AddScoped<ReviewWriter>();
        services.AddScoped<ICommandHandler<ApproveDepositCommand, ReviewOutcomeResponse>, ApproveDepositHandler>();
        services.AddScoped<ICommandHandler<RejectDepositCommand, ReviewOutcomeResponse>, RejectDepositHandler>();
        services.AddScoped<ICommandHandler<ConfirmCashPaymentCommand, ReviewOutcomeResponse>, ConfirmCashPaymentHandler>();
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

    /// <summary>La copia de seguridad de los comprobantes, desde el almacén que diga la configuración: el disco o el depósito S3.</summary>
    public static Task<(int Copied, int Present)> CopyProofsAsync(this IServiceProvider services, string folder, CancellationToken cancellationToken) =>
        ProofBackup.CopyAsync(services.GetRequiredService<IProofStore>(), folder, cancellationToken);

    public static IEndpointRouteBuilder MapPayments(this IEndpointRouteBuilder routes)
    {
        // Se lee al arrancar: una tarjeta encendida a medias detiene el host en lugar de fallar en el primer pedido
        _ = routes.ServiceProvider.GetRequiredService<CardSettings>();
        // Y el almacén de comprobantes, por lo mismo
        _ = routes.ServiceProvider.GetRequiredService<IProofStore>();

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

        var payments = routes
            .NewVersionedApi("Payments")
            .MapGroup("/api/v{version:apiVersion}")
            .HasApiVersion(new ApiVersion(1, 0));

        ListActiveBankAccountsEndpoint.Map(payments);
        GetOrderPaymentsEndpoint.Map(payments);
        ListDepositsEndpoint.Map(payments);
        ListCashPaymentsEndpoint.Map(payments);
        ListRefundsEndpoint.Map(payments);
        MarkRefundEndpoint.Map(payments, WriteRequests.Policy);
        CreateDepositAttemptEndpoint.Map(payments, WriteRequests.Policy);
        UploadProofEndpoint.Map(payments);
        DownloadProofEndpoint.Map(payments);
        ApproveDepositEndpoint.Map(payments);
        RejectDepositEndpoint.Map(payments);
        ConfirmCashPaymentEndpoint.Map(payments);
        CreateCardCheckoutEndpoint.Map(payments);
        VerifyCardPaymentEndpoint.Map(payments);
        ReceiveCardWebhookEndpoint.Map(routes);
        return routes;
    }
}
