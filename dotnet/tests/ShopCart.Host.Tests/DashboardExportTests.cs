// Datos de una pastelería y nombres en español: no se revisan con el diccionario
// cspell:disable
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// La descarga del reporte, <c>GET /api/v1/admin/dashboard/export</c>. Los archivos se abren de verdad: el libro como ZIP con XML y
/// el PDF por su tabla de referencias, y sus cifras son las que responden los reportes del panel.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class DashboardExportTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/admin/dashboard/export";
    private const string Range = "from=2026-03-01&to=2026-03-31";

    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private readonly DashboardData _data = new(database);

    public async ValueTask InitializeAsync() => await _data.ResetAsync();

    public async ValueTask DisposeAsync() => await _data.CleanAsync();

    [Fact]
    public async Task The_workbook_has_a_sheet_for_each_table_with_the_figures_of_the_panel()
    {
        using var response = await GetAsync($"format=xlsx&{Range}&granularity=month");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        response.Content.Headers.ContentDisposition!.ToString().ShouldBe("attachment; filename=\"reporte-ventas-2026-03-01_2026-03-31.xlsx\"");
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();

        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)));
        XDocument.Load(await archive.GetEntry("xl/workbook.xml")!.OpenAsync(TestContext.Current.CancellationToken)).Descendants(Sheet + "sheet")
            .Select(sheet => (string)sheet.Attribute("name")!)
            .ShouldBe(["Resumen", "Ventas por período", "Ventas por categoría", "Más vendidos"]);

        var summary = (await ApiClient.GetAsync(database, $"/api/v1/admin/dashboard/summary?{Range}", TestTokens.Sign(), Clock)).Body!;
        var cells = XDocument.Load(await archive.GetEntry("xl/worksheets/sheet1.xml")!.OpenAsync(TestContext.Current.CancellationToken))
            .Descendants(Sheet + "c").ToDictionary(cell => (string)cell.Attribute("r")!, cell => cell.Value);
        cells["A2"].ShouldBe("Del 2026-03-01 al 2026-03-31");
        cells["B5"].ShouldBe(summary["orders"]!.ToString());
        cells["B8"].ShouldBe((string)summary["net"]!);
        // En la tabla de períodos los importes son números, no texto
        var net = XDocument.Load(await archive.GetEntry("xl/worksheets/sheet2.xml")!.OpenAsync(TestContext.Current.CancellationToken)).Descendants(Sheet + "c")
            .Single(cell => (string)cell.Attribute("r")! == "E5");
        net.Attribute("t").ShouldBeNull();
        ((decimal)net.Element(Sheet + "v")!).ShouldBe(decimal.Parse((string)summary["net"]!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task The_document_is_a_pdf_whose_references_point_to_its_objects()
    {
        using var response = await GetAsync($"format=pdf&{Range}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        var bytes = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        var text = Encoding.Latin1.GetString(bytes);
        text.ShouldStartWith("%PDF-1.4\n");
        text.ShouldEndWith("%%EOF\n");

        var start = int.Parse(StartOfReferences().Match(text).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        text[start..].ShouldStartWith("xref\n");
        var offsets = Reference().Matches(text[start..])
            .Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        for (var index = 0; index < offsets.Count; index++)
        {
            text[offsets[index]..].ShouldStartWith($"{index + 1} 0 obj");
        }

        var pages = Streams(bytes, text);
        pages.ShouldContain("(Reporte de ventas)");
        pages.ShouldContain("(Del 2026-03-01 al 2026-03-31)");
        pages.ShouldContain("(Página 1 de ");
    }

    [Theory]
    [InlineData("", "format")]
    [InlineData("format=csv", "format")]
    [InlineData("format=", "format")]
    [InlineData("format=pdf&limit=51", "limit")]
    [InlineData("format=pdf&from=01-03-2026", "from")]
    public async Task A_parameter_that_does_not_fit_answers_400(string query, string field)
    {
        var reply = await ApiClient.GetAsync(database, $"{Path}?{query}", TestTokens.Sign(), Clock);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        reply.Body!["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldContain(field);
    }

    [Fact]
    public async Task The_export_asks_for_the_administrator()
    {
        var anonymous = await ApiClient.GetAsync(database, $"{Path}?format=pdf");
        var operatorRole = await ApiClient.GetAsync(database, $"{Path}?format=pdf", TestTokens.Sign(role: "Operator"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static FixedClock Clock => new(DashboardData.Now);

    private async Task<HttpResponseMessage> GetAsync(string query)
    {
        using var client = database.CreateClient(clock: Clock);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Path}?{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.Sign());
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Streams(byte[] bytes, string text)
    {
        var content = new StringBuilder();
        foreach (Match stream in Compressed().Matches(text))
        {
            var length = int.Parse(stream.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            using var inflated = new ZLibStream(new MemoryStream(bytes, stream.Index + stream.Length, length), CompressionMode.Decompress);
            using var reader = new StreamReader(inflated, Encoding.Latin1);
            content.Append(reader.ReadToEnd());
        }

        return content.ToString();
    }

    [GeneratedRegex(@"startxref\n(\d+)\n", RegexOptions.None, 1000)]
    private static partial Regex StartOfReferences();

    [GeneratedRegex(@"(\d{10}) 00000 n ", RegexOptions.None, 1000)]
    private static partial Regex Reference();

    [GeneratedRegex(@"<< /Length (\d+) /Filter /FlateDecode >>\nstream\n", RegexOptions.None, 1000)]
    private static partial Regex Compressed();
}
