using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Audit.Features.QueryAuditLog;

internal static class QueryAuditLogEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/audit-log", async (
                HttpContext context,
                IQueryHandler<QueryAuditLogQuery, PagedResult<AuditEntryResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var (query, issues) = QueryAuditLogRequest.Read(context.Request.Query);
                if (query is null)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                // Lo que el procedimiento rechazaba con el 50400: un rango vacío o al revés
                return query.From is { } from && query.To is { } to && from >= to
                    ? ApiResults.InvalidParameter(context, "From must be before To.")
                    : Results.Ok(await handler.HandleAsync(query, cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminQueryAuditLog")
            .WithTags("Audit")
            .WithSummary("Audit log")
            .Produces<PagedResult<AuditEntryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
