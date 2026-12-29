using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Audit.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Audit.Features.GetReconciliation;

internal sealed record GetReconciliationQuery(int Limit);

/// <summary>Un descuadre de importes o de inventario (<c>ReconciliationRow</c> en openapi.yaml).</summary>
public sealed record ReconciliationRowResponse(string Source, string Check, string EntityKey, string? Expected, string? Actual);

/// <summary>Lo mismo que <c>SP_Reconciliation_List</c>: las dos vistas de conciliación con una forma común; vacío cuando las cuentas cuadran.</summary>
internal sealed class GetReconciliationHandler(ReconciliationDbContext database)
    : IQueryHandler<GetReconciliationQuery, IReadOnlyList<ReconciliationRowResponse>>
{
    public async Task<IReadOnlyList<ReconciliationRowResponse>> HandleAsync(
        GetReconciliationQuery query, CancellationToken cancellationToken) =>
        await database.Database.SqlQuery<ReconciliationRowResponse>($"""
            SELECT TOP ({query.Limit}) Source, [Check], EntityKey, Expected, Actual
            FROM (
              SELECT CAST(N'Amounts' AS NVARCHAR(10)) AS Source, [Check], EntityKey,
                     CAST(Expected AS VARCHAR(25)) AS Expected, CAST(Actual AS VARCHAR(25)) AS Actual
              FROM dbo.VW_Reconciliation_Amounts
              UNION ALL
              SELECT N'Inventory', Issue, SKU, CAST(Expected AS VARCHAR(25)), CAST(Actual AS VARCHAR(25))
              FROM dbo.VW_Inventory_Reconciliation
            ) AS d
            ORDER BY Source, [Check], EntityKey
            """).ToListAsync(cancellationToken);
}

internal static class GetReconciliationEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/system/reconciliation", async (
                HttpContext context,
                IQueryHandler<GetReconciliationQuery, IReadOnlyList<ReconciliationRowResponse>> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var limit = QueryReader.Whole(context.Request.Query, "limit", 100, 1, 500, issues);
                return issues.Count > 0
                    ? ApiResults.ValidationFailed(context, issues)
                    : Results.Ok(await handler.HandleAsync(new GetReconciliationQuery(limit), cancellationToken));
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminGetReconciliation")
            .WithTags("Audit")
            .WithSummary("Current money and inventory discrepancies")
            .Produces<IReadOnlyList<ReconciliationRowResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
