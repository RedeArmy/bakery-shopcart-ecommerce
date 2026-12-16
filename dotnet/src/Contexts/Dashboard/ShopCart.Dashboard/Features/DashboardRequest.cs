using Microsoft.AspNetCore.Http;
using ShopCart.WebKernel;

namespace ShopCart.Dashboard.Features;

/// <summary>Lee el rango que comparten los reportes con las reglas de Zod de Express: dos días <c>yyyy-MM-dd</c>, ambos opcionales.</summary>
internal static class DashboardRequest
{
    public static (DateOnly? From, DateOnly? To) Range(IQueryCollection query, List<ValidationIssue> issues) =>
        (QueryReader.Day(query, "from", issues), QueryReader.Day(query, "to", issues));
}
