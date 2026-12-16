using Microsoft.AspNetCore.Http;
using ShopCart.WebKernel;

namespace ShopCart.Audit.Features.QueryAuditLog;

/// <summary>Lee la cadena de consulta con las reglas de Zod de Express: módulo de hasta 30 caracteres, clave de hasta 40, instantes ISO con zona.</summary>
internal static class QueryAuditLogRequest
{
    private const int MaxModuleLength = 30;
    private const int MaxEntityKeyLength = 40;

    public static (QueryAuditLogQuery? Query, IReadOnlyList<ValidationIssue> Issues) Read(IQueryCollection query)
    {
        var issues = new List<ValidationIssue>();
        var (page, size) = QueryReader.Paging(query, issues);
        var module = QueryReader.Text(query, "module", MaxModuleLength, issues);
        var entityKey = QueryReader.Text(query, "entityKey", MaxEntityKeyLength, issues);
        var from = QueryReader.Instant(query, "from", issues);
        var to = QueryReader.Instant(query, "to", issues);

        return issues.Count > 0 ? (null, issues) : (new QueryAuditLogQuery(module, entityKey, from, to, page, size), issues);
    }
}
