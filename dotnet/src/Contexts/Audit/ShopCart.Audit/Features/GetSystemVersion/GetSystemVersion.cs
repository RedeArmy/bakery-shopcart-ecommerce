using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Audit.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Audit.Features.GetSystemVersion;

internal sealed record GetSystemVersionQuery;

/// <summary>La versión de la aplicación, la del esquema y la de cada objeto programable (<c>SystemVersion</c> en openapi.yaml).</summary>
public sealed record SystemVersionResponse(string App, int SchemaVersion, IReadOnlyList<ObjectVersionResponse> Objects);

public sealed record ObjectVersionResponse(string ObjectName, string ObjectType, string Version, string Change);

/// <summary>Lee las tablas de control del ejecutor de migraciones (V0077); solo cuentan las migraciones V que se aplicaron.</summary>
internal sealed class GetSystemVersionHandler(ReconciliationDbContext database)
    : IQueryHandler<GetSystemVersionQuery, SystemVersionResponse>
{
    private static readonly string App = typeof(GetSystemVersionHandler).Assembly.GetName().Version!.ToString(3);

    public async Task<SystemVersionResponse> HandleAsync(GetSystemVersionQuery query, CancellationToken cancellationToken)
    {
        var schema = await database.Database.SqlQuery<int>(
                $"SELECT ISNULL(MAX(Number), 0) AS Value FROM dbo.SchemaVersion WHERE Type = 'V' AND IsSuccessful = 1")
            .ToListAsync(cancellationToken);
        var objects = await database.Database.SqlQuery<ObjectVersionResponse>($"""
            SELECT ObjectName, RTRIM(ObjectType) AS ObjectType, Version, Change
            FROM dbo.ObjectVersions WHERE IsCurrent = 1
            ORDER BY ObjectName
            """).ToListAsync(cancellationToken);
        return new SystemVersionResponse(App, schema[0], objects);
    }
}

internal static class GetSystemVersionEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/system/version", async (
                IQueryHandler<GetSystemVersionQuery, SystemVersionResponse> handler, CancellationToken cancellationToken) =>
                Results.Ok(await handler.HandleAsync(new GetSystemVersionQuery(), cancellationToken)))
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminGetSystemVersion")
            .WithTags("Audit")
            .WithSummary("Application, schema and procedure versions")
            .Produces<SystemVersionResponse>();
}
