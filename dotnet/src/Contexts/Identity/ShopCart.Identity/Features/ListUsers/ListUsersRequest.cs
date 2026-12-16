using Microsoft.AspNetCore.Http;
using ShopCart.WebKernel;

namespace ShopCart.Identity.Features.ListUsers;

/// <summary>Lee la cadena de consulta con las reglas de Zod de Express: búsqueda de hasta 100 caracteres, rol de 1 a 3, activo true o false.</summary>
internal static class ListUsersRequest
{
    private const int MaxSearchLength = 100;

    public static (ListUsersQuery? Query, IReadOnlyList<ValidationIssue> Issues) Read(IQueryCollection query)
    {
        var issues = new List<ValidationIssue>();
        var (page, size) = QueryReader.Paging(query, issues);
        var search = QueryReader.Text(query, "search", MaxSearchLength, issues);
        byte? roleId = query.ContainsKey("role") ? (byte)QueryReader.Whole(query, "role", 1, 1, 3, issues) : null;
        var isActive = QueryReader.Flag(query, "active", issues);

        return issues.Count > 0 ? (null, issues) : (new ListUsersQuery(search, roleId, isActive, page, size), issues);
    }
}
