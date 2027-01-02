using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Identity.Features;
using ShopCart.Identity.Features.AccountRecovery;
using ShopCart.Identity.Features.CreateAddress;
using ShopCart.Identity.Features.CurrentUser;
using ShopCart.Identity.Features.ListAddresses;
using ShopCart.Identity.Features.ListUsers;
using ShopCart.Identity.Features.PersonalData;
using ShopCart.Identity.Features.RefreshSession;
using ShopCart.Identity.Features.RegisterUser;
using ShopCart.Identity.Features.SecondFactor;
using ShopCart.Identity.Features.SetGuestContact;
using ShopCart.Identity.Features.SetUserStatus;
using ShopCart.Identity.Features.SignIn;
using ShopCart.Identity.Features.SignOut;
using ShopCart.Identity.Features.StartGuest;
using ShopCart.Identity.Features.UpdateAddress;
using ShopCart.Identity.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Identity;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class IdentityModule
{
    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; de <c>Users</c> la cuenta de la aplicación solo lee las columnas que V0022 le concede.</param>
    public static IServiceCollection AddIdentity(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<IdentityDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddDbContext<RegistrationDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure()));
        services.AddDbContext<AccountAdministrationDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure()));
        services.AddDbContext<GuestDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure()));
        services.AddDbContext<SessionDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure()));
        // La misma configuración de sesiones que Express: un valor ausente o corto en el pepper impide el arranque, como allí
        services.AddOptions<SessionSettings>()
            .Configure<IConfiguration>(SessionSettings.Read)
            .Validate(settings => settings.Pepper.Length >= SessionSettings.MinimumPepperLength,
                $"JWT_REFRESH_PEPPER must be set and have at least {SessionSettings.MinimumPepperLength} characters.")
            .ValidateOnStart();
        // La clave que cifra los secretos del segundo factor: sin ella (o si es corta) el servicio no arranca, como con el pepper
        services.AddOptions<SecondFactorSettings>()
            .Configure<IConfiguration>(SecondFactorSettings.Read)
            .Validate(settings => settings.EncryptionKey.Length >= SecondFactorSettings.MinimumKeyLength,
                $"MFA_ENCRYPTION_KEY must be set and have at least {SecondFactorSettings.MinimumKeyLength} characters.")
            .ValidateOnStart();
        // Contraseñas filtradas (ADR-0040): sin los registros del cliente HTTP, que escribirían el prefijo del resumen en la consola
        services.AddHttpClient<BreachedPasswords>(client =>
            {
                client.BaseAddress = BreachedPasswords.ServiceAddress;
                client.Timeout = TimeSpan.FromSeconds(2);
                client.DefaultRequestHeaders.UserAgent.ParseAdd("ShopCart");
            })
            .RemoveAllLoggers();
        // Un solo cupo para el proceso entero: un turno por núcleo (ProcessorCount respeta el límite de CPU del contenedor)
        services.AddSingleton(_ => new HashingGate(Environment.ProcessorCount, HashingGate.DefaultPatience));
        services.AddSingleton<RefreshTokenPurge>();
        services.AddHostedService(provider => provider.GetRequiredService<RefreshTokenPurge>());
        services.AddSingleton<GuestAccountPurge>();
        services.AddHostedService(provider => provider.GetRequiredService<GuestAccountPurge>());
        services.AddScoped<SessionStore>();
        services.AddScoped<AccountSecurityStore>();
        services.AddScoped<AccountRecoveryService>();
        services.AddScoped<PersonalDataStore>();
        services.AddScoped<PersonalDataService>();
        services.AddScoped<SecondFactorStore>();
        services.AddScoped<SecondFactorAccess>();
        services.AddSingleton<SecondFactorKeys>();
        services.AddScoped<GuestStore>();
        services.AddScoped<RefreshTokens>();
        services.AddScoped<SessionIssuer>();
        services.AddScoped<ICommandHandler<SignInCommand, SignInOutcome>, SignInHandler>();
        services.AddScoped<ICommandHandler<VerifySecondFactorCommand, SessionResponse>, VerifySecondFactorHandler>();
        services.AddScoped<ICommandHandler<StartEnrolmentCommand, SecondFactorSetup>, StartEnrolmentHandler>();
        services.AddScoped<ICommandHandler<ConfirmEnrolmentCommand, SecondFactorEnrolment>, ConfirmEnrolmentHandler>();
        services.AddScoped<ICommandHandler<RefreshSessionCommand, SessionResponse>, RefreshSessionHandler>();
        services.AddScoped<ICommandHandler<SignOutCommand, bool>, SignOutHandler>();
        services.AddScoped<ICommandHandler<StartGuestCommand, SessionResponse>, StartGuestHandler>();
        services.AddScoped<ICommandHandler<SetGuestContactCommand, UserProfileResponse>, SetGuestContactHandler>();
        services.AddScoped<IQueryHandler<CurrentUserQuery, UserProfileResponse?>, CurrentUserHandler>();
        services.AddScoped<ICommandHandler<SetUserStatusCommand, UserStatusResponse>, SetUserStatusHandler>();
        services.AddScoped<ICommandHandler<RegisterUserCommand, RegisteredUserResponse>, RegisterUserHandler>();
        services.AddScoped<IQueryHandler<ListAddressesQuery, IReadOnlyList<AddressResponse>>, ListAddressesHandler>();
        services.AddScoped<ICommandHandler<CreateAddressCommand, AddressIdResponse>, CreateAddressHandler>();
        services.AddScoped<ICommandHandler<UpdateAddressCommand, AddressIdResponse>, UpdateAddressHandler>();
        return services.AddScoped<IQueryHandler<ListUsersQuery, PagedResult<UserAccountResponse>>, ListUsersHandler>();
    }

    public static IEndpointRouteBuilder MapIdentity(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Users")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0));

        ListUsersEndpoint.Map(administration);
        SetUserStatusEndpoint.Map(administration, WriteRequests.Policy);

        var authentication = routes
            .NewVersionedApi("Authentication")
            .MapGroup("/api/v{version:apiVersion}/auth")
            .HasApiVersion(new ApiVersion(1, 0));

        RegisterUserEndpoint.Map(authentication);
        SignInEndpoint.Map(authentication);
        VerifySecondFactorEndpoint.Map(authentication);
        EnrolSecondFactorEndpoints.Map(authentication);
        RefreshSessionEndpoint.Map(authentication);
        SignOutEndpoint.Map(authentication);
        CurrentUserEndpoint.Map(authentication);
        StartGuestEndpoint.Map(authentication);
        SetGuestContactEndpoint.Map(authentication);
        AccountRecoveryEndpoints.Map(authentication);

        var account = routes
            .NewVersionedApi("Account")
            .MapGroup("/api/v{version:apiVersion}/account")
            .HasApiVersion(new ApiVersion(1, 0));

        PersonalDataEndpoints.Map(account);

        var addresses = routes
            .NewVersionedApi("Addresses")
            .MapGroup("/api/v{version:apiVersion}/addresses")
            .HasApiVersion(new ApiVersion(1, 0));

        ListAddressesEndpoint.Map(addresses);
        CreateAddressEndpoint.Map(addresses, WriteRequests.Policy);
        UpdateAddressEndpoint.Map(addresses, WriteRequests.Policy);
        return routes;
    }
}
