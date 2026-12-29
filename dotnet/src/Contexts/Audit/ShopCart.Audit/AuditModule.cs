using Asp.Versioning;
using Asp.Versioning.Builder;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopCart.Audit.Features.GetReconciliation;
using ShopCart.Audit.Features.GetSystemVersion;
using ShopCart.Audit.Features.QueryAuditLog;
using ShopCart.Audit.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.Audit;

/// <summary>Punto de entrada público del contexto: el Host solo conoce estos dos métodos.</summary>
public static class AuditModule
{
    /// <summary>Consultar la bitácora: 30 por minuto por cuenta, el límite que antes aplicaba Express (docs/api/conventions.md).</summary>
    internal static readonly RateLimitPolicy QueryPolicy = new("audit", 30, TimeSpan.FromMinutes(1), PerAccount: true);

    /// <param name="connectionString">Cadena de la base de ShopCart, resuelta al primer uso; la consulta solo lee <c>AuditLog</c> y el nombre de <c>Users</c>.</param>
    public static IServiceCollection AddAudit(this IServiceCollection services, Func<IServiceProvider, string> connectionString)
    {
        services.AddDbContext<AuditDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure())
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
        services.AddDbContext<ReconciliationDbContext>((provider, options) => options
            .UseSqlServer(connectionString(provider), sql => sql.EnableRetryOnFailure()));
        services.AddSingleton<AmountReconciliation>();
        services.AddHostedService(provider => provider.GetRequiredService<AmountReconciliation>());
        return services
            .AddScoped<IQueryHandler<GetSystemVersionQuery, SystemVersionResponse>, GetSystemVersionHandler>()
            .AddScoped<IQueryHandler<GetReconciliationQuery, IReadOnlyList<ReconciliationRowResponse>>, GetReconciliationHandler>()
            .AddScoped<IQueryHandler<QueryAuditLogQuery, PagedResult<AuditEntryResponse>>, QueryAuditLogHandler>();
    }

    public static IEndpointRouteBuilder MapAudit(this IEndpointRouteBuilder routes)
    {
        var administration = routes
            .NewVersionedApi("Audit")
            .MapGroup("/api/v{version:apiVersion}/admin")
            .HasApiVersion(new ApiVersion(1, 0))
            .RequireRateLimit(QueryPolicy);

        QueryAuditLogEndpoint.Map(administration);
        GetSystemVersionEndpoint.Map(administration);
        GetReconciliationEndpoint.Map(administration);
        return routes;
    }
}
