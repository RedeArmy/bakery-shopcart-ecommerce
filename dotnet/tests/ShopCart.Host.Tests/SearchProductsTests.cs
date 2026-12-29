// Los datos de estas pruebas son productos y categorías de una pastelería, en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Contrato de <c>GET /api/v1/products</c>: la búsqueda pública con filtros, orden y paginación.</summary>
[Trait("Category", "Database")]
public sealed class SearchProductsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/products";

    private readonly CatalogueData _data = new(database);

    /// <summary>Cada caso se pide a la API y al procedimiento con los mismos criterios; las dos respuestas deben ser iguales.</summary>
    private sealed record Case(
        string Name,
        string? Text = null,
        string? Category = null,
        string? Min = null,
        string? Max = null,
        bool InStock = false,
        string Sort = "name",
        int Page = 1,
        int Size = 20);

    private static readonly Case[] Cases =
    [
        new("everything, by name"),
        new("a word of the name, in any case", Text: "CHOCOLATE"),
        new("a word that is only in a category name", Text: "boda"),
        new("a word of the description", Text: "ganache"),
        new("a percent sign is text, not a pattern", Text: "100%"),
        new("an underscore is text, not a pattern", Text: "_"),
        new("text around with spaces", Text: "  avena  "),
        new("no product matches", Text: "zzz"),
        new("a category and its descendants", Category: "Pasteles"),
        new("a leaf category", Category: "Pasteles de boda"),
        new("an inactive category still reaches its active children", Category: "Temporada"),
        new("a price range keeps only the variants inside it", Min: "10.00", Max: "150.00"),
        new("a minimum price", Min: "100.00"),
        new("a maximum price", Max: "10.00"),
        new("only what can be bought now", InStock: true),
        new("price, ascending", Sort: "price_asc"),
        new("price, descending", Sort: "price_desc"),
        new("newest first", Sort: "newest"),
        new("second page of two", Page: 2, Size: 2),
        new("a page of one", Size: 1),
        new("a page after the last one", Page: 9),
        new("category, text and stock together", Text: "a", Category: "Galletas", InStock: true, Sort: "price_desc"),
    ];

    public async ValueTask InitializeAsync() => await _data.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Responds_what_the_stored_procedure_responds_for_every_combination_of_criteria()
    {
        var mismatches = new List<string>();
        foreach (var testCase in Cases)
        {
            var response = await ApiClient.GetAsync(database, Path + await QueryString(testCase));
            var expected = await ProcedureAnswer(testCase);
            if (response.Status != HttpStatusCode.OK || !Oracle.SameJson(response.Body, expected))
            {
                mismatches.Add($"{testCase.Name}\n  served:   {response.Body}\n  expected: {expected.ToJsonString()}");
            }
        }

        mismatches.ShouldBeEmpty(string.Join("\n", mismatches));
    }

    [Fact]
    public async Task Hides_what_the_public_cannot_buy()
    {
        var response = await ApiClient.GetAsync(database, Path);

        // Sin "Pastel retirado" (desactivado) ni "Pastel sin presentaciones" (sin variantes activas)
        Names(response).ShouldBe(["Cupcake navideño", "Galleta de avena", "Pan dulce 100% casero", "Pastel de chocolate"]);
    }

    [Fact]
    public async Task Prices_and_counts_a_product_only_with_the_variants_that_pass_the_price_filter()
    {
        var response = await ApiClient.GetAsync(database, Path + "?min=10.00&max=150.00&q=chocolate");

        var chocolate = response.Body!["items"]![0]!;
        ((string)chocolate["minPrice"]!).ShouldBe("145.00");
        ((string)chocolate["maxPrice"]!).ShouldBe("145.00");
        // PC-12 queda fuera del rango, así que no cuenta: PC-8 tiene 10 menos 2 reservadas
        chocolate["available"]!.GetValue<int>().ShouldBe(8);
    }

    [Fact]
    public async Task Offers_the_most_packs_of_one_variant_because_the_variants_share_their_stock()
    {
        var response = await ApiClient.GetAsync(database, Path + "?q=avena");

        var oats = response.Body!["items"]![0]!;
        ((string)oats["minPrice"]!).ShouldBe("3.50");
        ((string)oats["maxPrice"]!).ShouldBe("36.00");
        oats["available"]!.GetValue<int>().ShouldBe(50);
        ((string)oats["primaryImageUrl"]!).ShouldBe("/img/avena.jpg");
    }

    [Fact]
    public async Task Reports_the_whole_total_and_echoes_the_page_asked_for()
    {
        var response = await ApiClient.GetAsync(database, Path + "?page=2&size=1");

        response.Body!["total"]!.GetValue<int>().ShouldBe(4);
        response.Body["page"]!.GetValue<int>().ShouldBe(2);
        response.Body["size"]!.GetValue<int>().ShouldBe(1);
        response.Body["items"]!.AsArray().Count.ShouldBe(1);
    }

    [Fact]
    public async Task Still_reports_how_many_there_are_for_a_page_beyond_the_last()
    {
        var response = await ApiClient.GetAsync(database, Path + "?page=9");

        response.Body!["items"]!.AsArray().ShouldBeEmpty();
        response.Body["total"]!.GetValue<int>().ShouldBe(4);
        response.Body["page"]!.GetValue<int>().ShouldBe(9);
    }

    [Theory]
    [InlineData("page=0", "page")]
    [InlineData("page=abc", "page")]
    [InlineData("size=0", "size")]
    [InlineData("size=101", "size")]
    [InlineData("category=0", "category")]
    [InlineData("category=x", "category")]
    [InlineData("min=10", "min")]
    [InlineData("max=1,50", "max")]
    [InlineData("available=maybe", "available")]
    [InlineData("sort=cheapest", "sort")]
    public async Task Answers_a_validation_error_naming_the_field_that_fails(string query, string field)
    {
        var response = await ApiClient.GetAsync(database, $"{Path}?{query}");

        response.Status.ShouldBe(HttpStatusCode.BadRequest);
        response.Body!["error"]!["code"]!.GetValue<string>().ShouldBe("VALIDATION_ERROR");
        response.Body["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldContain(field);
        OpenApiContract.Load().Check("GET", Path, 400, response.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reports_every_invalid_field_at_once()
    {
        var response = await ApiClient.GetAsync(database, $"{Path}?page=0&size=500&sort=x");

        response.Body!["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldBe(["page", "size", "sort"], ignoreOrder: true);
    }

    [Fact]
    public async Task Rejects_a_text_longer_than_one_hundred_characters()
    {
        var response = await ApiClient.GetAsync(database, $"{Path}?q={new string('a', 101)}");

        response.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    // Sin distinguir mayúsculas ni tildes, con la «ñ» como «n», en el nombre, la descripción y la categoría
    [Theory]
    [InlineData("navideño", "Cupcake navideño")]
    [InlineData("NAVIDEÑO", "Cupcake navideño")]
    [InlineData("navideno", "Cupcake navideño")]
    [InlineData("NAVIDENO", "Cupcake navideño")]
    [InlineData("navide\u006e\u0303o", "Cupcake navideño")]
    [InlineData("HÚMEDO", "Pastel de chocolate")]
    [InlineData("humedo", "Pastel de chocolate")]
    [InlineData("gánache", "Pastel de chocolate")]
    [InlineData("navidenos", null)]
    [InlineData("hu\u0301medo", "Pastel de chocolate")]
    public async Task Searches_accents_and_the_enie(string text, string? found)
    {
        var response = await ApiClient.GetAsync(database, $"{Path}?q={Uri.EscapeDataString(text)}");

        response.Status.ShouldBe(HttpStatusCode.OK);
        Names(response).ShouldBe(found is null ? [] : [found]);
    }

    [Fact]
    public async Task Fulfils_the_openapi_contract()
    {
        var response = await ApiClient.GetAsync(database, Path + "?size=2");

        OpenApiContract.Load().Check("GET", Path, (int)response.Status, response.Body).ShouldBeEmpty();
    }

    private static string[] Names(ApiResponse response) =>
        [.. response.Body!["items"]!.AsArray().Select(item => (string)item!["name"]!)];

    private async Task<string> QueryString(Case testCase)
    {
        var parts = new List<string>();
        if (testCase.Text is not null)
        {
            parts.Add("q=" + Uri.EscapeDataString(testCase.Text));
        }

        if (testCase.Category is not null)
        {
            parts.Add("category=" + await _data.CategoryId(testCase.Category));
        }

        if (testCase.Min is not null)
        {
            parts.Add("min=" + testCase.Min);
        }

        if (testCase.Max is not null)
        {
            parts.Add("max=" + testCase.Max);
        }

        if (testCase.InStock)
        {
            parts.Add("available=true");
        }

        parts.Add("sort=" + testCase.Sort);
        parts.Add("page=" + testCase.Page.ToString(CultureInfo.InvariantCulture));
        parts.Add("size=" + testCase.Size.ToString(CultureInfo.InvariantCulture));
        return "?" + string.Join('&', parts);
    }

    /// <summary>
    /// El procedimiento que reemplaza la ruta, con la forma de página del contrato. El procedimiento lee el total de las filas de la página,
    /// así que una página vacía se compara con el total de la primera página de la misma búsqueda.
    /// </summary>
    private async Task<JsonNode> ProcedureAnswer(Case testCase)
    {
        var rows = await RunProcedure(testCase, testCase.Page, testCase.Size);
        var counted = rows.Count > 0 ? rows : await RunProcedure(testCase, 1, 1);
        return new JsonObject
        {
            ["items"] = Oracle.Rows(rows),
            ["page"] = testCase.Page,
            ["size"] = testCase.Size,
            ["total"] = counted.Count == 0 ? 0 : Convert.ToInt32(counted[0]["TotalCount"], CultureInfo.InvariantCulture),
        };
    }

    private async Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> RunProcedure(Case testCase, int page, int size)
    {
        int? categoryId = testCase.Category is null ? null : await _data.CategoryId(testCase.Category);
        return await database.QueryAsync(
            "EXEC dbo.SP_Products_Search @Query = @q, @IDCategory = @category, @MinPrice = @min, @MaxPrice = @max, @InStockOnly = @stock, @IncludeInactive = 0, @SortBy = @sort, @PageNumber = @page, @PageSize = @size",
            ("@q", testCase.Text?.Trim()),
            ("@category", categoryId),
            ("@min", testCase.Min is null ? null : decimal.Parse(testCase.Min, CultureInfo.InvariantCulture)),
            ("@max", testCase.Max is null ? null : decimal.Parse(testCase.Max, CultureInfo.InvariantCulture)),
            ("@stock", testCase.InStock),
            ("@sort", testCase.Sort),
            ("@page", page),
            ("@size", size));
    }
}
