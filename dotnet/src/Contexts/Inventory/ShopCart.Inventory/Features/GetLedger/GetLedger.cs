using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using ShopCart.Inventory.Domain;
using ShopCart.Inventory.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Inventory.Features.GetLedger;

/// <summary>Los filtros ya validados. <c>From</c> es inclusivo y <c>To</c> exclusivo, ambos en UTC.</summary>
public sealed record GetLedgerQuery(int VariantId, DateTime? From, DateTime? To, int Page, int Size);

/// <summary>Un renglón del libro (<c>LedgerEntry</c> en openapi.yaml). El identificador es BIGINT y viaja como texto.</summary>
public sealed record LedgerEntryResponse(
    string IdInventoryMovement,
    string MovementType,
    int Quantity,
    int ResultingBalance,
    string Reason,
    int IdUser,
    string UserName,
    int? IdOrder,
    string CreatedAt);

internal sealed class GetLedgerHandler(InventoryDbContext database)
    : IQueryHandler<GetLedgerQuery, Result<PagedResult<LedgerEntryResponse>>>
{
    public async Task<Result<PagedResult<LedgerEntryResponse>>> HandleAsync(GetLedgerQuery query, CancellationToken cancellationToken)
    {
        var holder = await database.Stock
            .Where(row => row.Id == query.VariantId)
            .Select(row => (int?)row.StockHolderId)
            .SingleOrDefaultAsync(cancellationToken);
        if (holder is not { } id)
        {
            return Result.Failure<PagedResult<LedgerEntryResponse>>(InventoryRules.NotFound);
        }

        var from = query.From;
        var to = query.To;
        var filtered = database.Movements.Where(movement =>
            movement.VariantId == id
            && (from == null || movement.CreatedAt >= from)
            && (to == null || movement.CreatedAt < to));

        var total = await filtered.CountAsync(cancellationToken);
        // Por identificador y no por fecha: dos movimientos pueden compartir el milisegundo, y el identificador crece en el orden
        // en que se confirmaron bajo el bloqueo de la variante
        // La página se arma primero con los identificadores, que salen del índice; las uniones se hacen solo con sus renglones. Unir
        // antes de saltar filas buscaba cada movimiento de las páginas anteriores para después descartarlo
        var page = filtered
            .OrderByDescending(movement => movement.Id)
            .Select(movement => movement.Id)
            .Skip((int)Math.Min((query.Page - 1L) * query.Size, int.MaxValue))
            .Take(query.Size);
        var rows = await (
            from pageId in page
            join movement in database.Movements on pageId equals movement.Id
            join type in database.MovementTypes on movement.TypeId equals type.Id
            join author in database.Authors on movement.UserId equals author.Id
            orderby movement.Id descending
            select new
            {
                movement.Id,
                MovementType = type.Name,
                movement.Quantity,
                movement.ResultingBalance,
                movement.Reason,
                movement.UserId,
                UserName = author.FullName,
                movement.OrderId,
                movement.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new LedgerEntryResponse(
                row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                row.MovementType,
                row.Quantity,
                row.ResultingBalance,
                row.Reason,
                row.UserId,
                row.UserName,
                row.OrderId,
                ApiDates.Instant(row.CreatedAt)))
            .ToList();
        return Result.Success(new PagedResult<LedgerEntryResponse>(items, query.Page, query.Size, total));
    }
}

internal static class GetLedgerEndpoint
{
    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/inventory/ledger", async (
                HttpContext context,
                IQueryHandler<GetLedgerQuery, Result<PagedResult<LedgerEntryResponse>>> handler,
                CancellationToken cancellationToken) =>
            {
                var request = context.Request.Query;
                var issues = new List<ValidationIssue>();
                var (page, size) = QueryReader.Paging(request, issues);
                // Obligatoria: el 0 por defecto queda fuera del mínimo y deja su error
                if (!request.ContainsKey("variant"))
                {
                    issues.Add(new ValidationIssue("variant", "variant is required"));
                }

                var variant = QueryReader.Whole(request, "variant", 0, 1, int.MaxValue, issues);
                var from = QueryReader.Instant(request, "from", issues);
                var to = QueryReader.Instant(request, "to", issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                if (from is { } start && to is { } end && start >= end)
                {
                    return InventoryHttp.Failed(context, InventoryRules.EmptyRange);
                }

                var result = await handler.HandleAsync(new GetLedgerQuery(variant, from, to, page, size), cancellationToken);
                return result.IsSuccess ? Results.Ok(result.Value) : InventoryHttp.Failed(context, result.Error);
            })
            .RequireRoles(AccessRoles.Operator, AccessRoles.Administrator)
            .WithName("adminGetLedger")
            .WithTags("Inventory")
            .WithSummary("Ledger of a variant, newest first")
            .Produces<PagedResult<LedgerEntryResponse>>()
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorBody>(StatusCodes.Status404NotFound);
}
