// Las etiquetas del reporte van en español y no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using ShopCart.Dashboard.Domain;
using ShopCart.Dashboard.Infrastructure.ReportFiles;
using ShopCart.Dashboard.Reports;
using ShopCart.SharedKernel;
using ShopCart.WebKernel;
using ShopCart.WebKernel.Authentication;

namespace ShopCart.Dashboard.Features.ExportReport;

internal sealed record ExportReportQuery(ReportRange Range, Granularity Granularity, int Top, DateTimeOffset Now);

/// <summary>
/// Reúne los mismos cuatro reportes que muestra el panel (resumen, ventas por período, por categoría y más vendidos) para un período,
/// preguntando a las mismas consultas, así que el archivo y la pantalla no pueden decir cosas distintas. Van una tras otra: comparten
/// el contexto de la base.
/// </summary>
internal sealed class ExportReportHandler(
    IQueryHandler<GetSummaryQuery, SummaryResponse> summaries,
    IQueryHandler<GetSalesByPeriodQuery, IReadOnlyList<SalesPointResponse>> sales,
    IQueryHandler<GetSalesByCategoryQuery, IReadOnlyList<CategorySalesResponse>> categories,
    IQueryHandler<GetTopProductsQuery, IReadOnlyList<TopProductResponse>> products)
    : IQueryHandler<ExportReportQuery, Report>
{
    public async Task<Report> HandleAsync(ExportReportQuery query, CancellationToken cancellationToken)
    {
        var summary = await summaries.HandleAsync(new GetSummaryQuery(query.Range, query.Now), cancellationToken);
        var periods = await sales.HandleAsync(new GetSalesByPeriodQuery(query.Range, query.Granularity), cancellationToken);
        var sold = await categories.HandleAsync(new GetSalesByCategoryQuery(query.Range), cancellationToken);
        var best = await products.HandleAsync(new GetTopProductsQuery(query.Range, query.Top), cancellationToken);

        return new Report(
            "Reporte de ventas",
            $"Del {summary.FromDate} al {summary.ToDate}",
            query.Now,
            [
                new("Resumen",
                    [new("Indicador", ColumnKind.Text), new("Valor", ColumnKind.Text)],
                    [
                        ["Pedidos pagados", Number(summary.Orders)],
                        ["Venta bruta (Q)", summary.Gross],
                        ["Devuelto (Q)", summary.Returned],
                        ["Venta neta (Q)", summary.Net],
                        ["Ticket promedio (Q)", summary.AverageTicket],
                        ["Pedidos esperando pago", Number(summary.PendingPaymentOrders)],
                        ["Depósitos en revisión", Number(summary.DepositsUnderReview)],
                        ["Carritos abandonados", Number(summary.AbandonedCarts)],
                    ]),
                new("Ventas por período",
                    [
                        new("Período", ColumnKind.Text), new("Pedidos", ColumnKind.Integer), new("Bruto", ColumnKind.Money),
                        new("Devuelto", ColumnKind.Money), new("Neto", ColumnKind.Money), new("Ticket promedio", ColumnKind.Money),
                    ],
                    [.. periods.Select(row => (IReadOnlyList<string>)
                        [row.PeriodStart, Number(row.Orders), row.Gross, row.Returned, row.Net, row.AverageTicket])]),
                new("Ventas por categoría",
                    [
                        new("Categoría", ColumnKind.Text), new("Pedidos", ColumnKind.Integer), new("Unidades", ColumnKind.Integer),
                        new("Neto", ColumnKind.Money),
                    ],
                    [.. sold.Select(row => (IReadOnlyList<string>)[row.CategoryName, Number(row.Orders), Number(row.Units), row.Net])]),
                new("Más vendidos",
                    [
                        new("#", ColumnKind.Integer), new("Producto", ColumnKind.Text), new("Unidades", ColumnKind.Integer),
                        new("Neto", ColumnKind.Money),
                    ],
                    [.. best.Select(row => (IReadOnlyList<string>)[Number(row.Position), row.ProductName, Number(row.Units), row.Net])]),
            ]);
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

internal static class ExportReportEndpoint
{
    private const int DefaultTop = 10;
    private const int MaxTop = 50;
    private const string Excel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private static readonly string[] Formats = ["xlsx", "pdf"];

    public static void Map(RouteGroupBuilder group) =>
        group.MapGet("/dashboard/export", async (
                HttpContext context,
                IClock clock,
                IQueryHandler<ExportReportQuery, Report> handler,
                CancellationToken cancellationToken) =>
            {
                var issues = new List<ValidationIssue>();
                var request = context.Request.Query;
                var (from, to) = DashboardRequest.Range(request, issues);
                var granularity = GranularityExtensions.Parse(
                    QueryReader.Choice(request, "granularity", GranularityExtensions.Names, "day", issues));
                // El formato es obligatorio: sin él, o con otro valor, es un error de validación
                var format = QueryReader.Choice(request, "format", Formats, string.Empty, issues);
                if (!request.ContainsKey("format"))
                {
                    issues.Add(new ValidationIssue("format", $"Expected one of: {string.Join(", ", Formats)}"));
                }

                var top = QueryReader.Whole(request, "limit", DefaultTop, 1, MaxTop, issues);
                if (issues.Count > 0)
                {
                    return ApiResults.ValidationFailed(context, issues);
                }

                var now = clock.UtcNow;
                var range = ReportRange.Resolve(from, to, now);
                if (range.Violation(granularity) is { } message)
                {
                    return ApiResults.InvalidParameter(context, message);
                }

                var report = await handler.HandleAsync(new ExportReportQuery(range, granularity, top, now), cancellationToken);
                var name = $"reporte-ventas-{ApiDates.Day(range.From)}_{ApiDates.Day(range.To)}.{format}";
                context.Response.Headers.ContentDisposition = $"attachment; filename=\"{name}\"";
                context.Response.Headers.CacheControl = "no-store";
                return format == "pdf"
                    ? Results.Bytes(PdfWriter.Write(report), "application/pdf")
                    : Results.Bytes(XlsxWriter.Write(report), Excel);
            })
            .RequireRoles(AccessRoles.Administrator)
            .WithName("adminDashboardExport")
            .WithTags("Dashboard")
            .WithSummary("The sales report as an Excel or PDF file")
            .Produces<byte[]>(StatusCodes.Status200OK, "application/pdf", Excel)
            .Produces<ApiErrorBody>(StatusCodes.Status400BadRequest);
}
