using Microsoft.EntityFrameworkCore;
using ShopCart.Audit.Infrastructure;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;

namespace ShopCart.Audit.Features.QueryAuditLog;

/// <summary>La bitácora de auditoría, lo más reciente primero. Solo lectura: nadie la cambia desde aquí.</summary>
internal sealed class QueryAuditLogHandler(AuditDbContext database)
    : IQueryHandler<QueryAuditLogQuery, PagedResult<AuditEntryResponse>>
{
    public async Task<PagedResult<AuditEntryResponse>> HandleAsync(QueryAuditLogQuery query, CancellationToken cancellationToken)
    {
        var module = query.Module;
        var entityKey = query.EntityKey;
        var from = query.From;
        var to = query.To;

        var filtered = database.AuditLog.Where(entry =>
            (module == null || entry.Module == module)
            && (entityKey == null || entry.EntityKey == entityKey)
            && (from == null || entry.CreatedAt >= from)
            && (to == null || entry.CreatedAt < to));

        var total = await filtered.CountAsync(cancellationToken);
        var rows = await (
            from entry in filtered
            join author in database.Authors on entry.UserId equals author.Id into authors
            from author in authors.DefaultIfEmpty()
            orderby entry.Id descending
            select new
            {
                entry.Id,
                entry.Module,
                entry.EntityName,
                entry.EntityKey,
                entry.Action,
                entry.PreviousValue,
                entry.NewValue,
                entry.UserId,
                UserName = author == null ? null : author.FullName,
                entry.CreatedAt,
            })
            .Skip((query.Page - 1) * query.Size)
            .Take(query.Size)
            .ToListAsync(cancellationToken);

        var items = rows
            .Select(row => new AuditEntryResponse(
                row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                row.Module,
                row.EntityName,
                row.EntityKey,
                row.Action,
                row.PreviousValue,
                row.NewValue,
                row.UserId,
                row.UserName,
                ApiDates.Instant(row.CreatedAt)))
            .ToList();
        return new PagedResult<AuditEntryResponse>(items, query.Page, query.Size, total);
    }
}
