// Los datos de estas pruebas son productos y categorías de una pastelería, en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las lecturas del catálogo para el administrador (<c>/api/v1/admin/categories</c>, <c>/admin/products</c> y <c>/admin/products/{id}</c>):
/// devuelven lo mismo que los procedimientos con <c>@IncludeInactive = 1</c>, solo las ve un administrador y lo desactivado, que el
/// público no ve, aparece aquí.
/// </summary>
[Trait("Category", "Database")]
public sealed class AdminCatalogueReadsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private readonly CatalogueData _data = new(database);

    public async ValueTask InitializeAsync() => await _data.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Administrator => TestTokens.Sign();

    [Fact]
    public async Task Lists_every_category_flat_and_as_the_stored_procedure_does()
    {
        var reply = await ApiClient.GetAsync(database, "/api/v1/admin/categories", Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var rows = await database.QueryAsync("EXEC dbo.SP_Categories_List @IncludeInactive = 1");
        Oracle.SameJson(reply.Body, Oracle.Rows(rows)).ShouldBeTrue(reply.Body!.ToJsonString());
        // Por nombre, con la desactivada y sin árbol: el padre va por identificador
        reply.Body.AsArray().Select(category => (string)category!["name"]!)
            .ShouldBe(["Galletas", "Navidad", "Pasteles", "Pasteles de boda", "Temporada"]);
        reply.Body.AsArray().ShouldAllBe(category => !category!.AsObject().ContainsKey("children"));
        OpenApiContract.Load().Check("GET", "/api/v1/admin/categories", 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Searches_the_products_the_public_does_not_see()
    {
        var reply = await ApiClient.GetAsync(database, "/api/v1/admin/products?size=100", Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var names = reply.Body!["items"]!.AsArray().Select(item => (string)item!["name"]!).ToList();
        names.ShouldContain("Pastel retirado");
        names.ShouldContain("Pastel sin presentaciones");
        var @public = await ApiClient.GetAsync(database, "/api/v1/products?size=100");
        @public.Body!["items"]!.AsArray().Select(item => (string)item!["name"]!).ShouldNotContain("Pastel retirado");
        OpenApiContract.Load().Check("GET", "/api/v1/admin/products", 200, reply.Body).ShouldBeEmpty();
    }

    public static TheoryData<string, string> Searches => new()
    {
        { "", "" },
        { "?q=pastel", "@Query = N'pastel'" },
        { "?available=true", "@InStockOnly = 1" },
        { "?min=50.00&max=150.00", "@MinPrice = 50, @MaxPrice = 150" },
        { "?sort=price_desc&size=2&page=2", "@SortBy = 'price_desc', @PageSize = 2, @PageNumber = 2" },
        { "?sort=newest", "@SortBy = 'newest'" },
    };

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task Answers_the_search_as_the_stored_procedure_does_with_the_inactive_included(string queryString, string arguments)
    {
        var reply = await ApiClient.GetAsync(database, "/api/v1/admin/products" + queryString, Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var rows = await database.QueryAsync($"EXEC dbo.SP_Products_Search @IncludeInactive = 1{(arguments.Length == 0 ? string.Empty : ", " + arguments)}");
        var expected = Oracle.Rows(rows);
        Oracle.SameJson(reply.Body!["items"], expected).ShouldBeTrue($"Served: {reply.Body}\nExpected: {expected.ToJsonString()}");
        reply.Body["total"]!.GetValue<int>().ShouldBe(rows.Count == 0 ? 0 : Convert.ToInt32(rows[0]["TotalCount"], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Rejects_a_search_with_a_bad_filter_with_the_error_of_the_contract()
    {
        var reply = await ApiClient.GetAsync(database, "/api/v1/admin/products?size=0", Administrator);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("VALIDATION_ERROR");
        OpenApiContract.Load().Check("GET", "/api/v1/admin/products", 400, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Pastel de chocolate")]
    [InlineData("Pastel retirado")]
    [InlineData("Pastel sin presentaciones")]
    [InlineData("Galleta de avena")]
    public async Task Responds_the_product_as_the_stored_procedure_does_with_the_inactive_included(string name)
    {
        var id = await _data.ProductId(name);

        var reply = await ApiClient.GetAsync(database, $"/api/v1/admin/products/{id}", Administrator);

        reply.Status.ShouldBe(HttpStatusCode.OK);
        var row = (await database.QueryAsync("EXEC dbo.SP_Products_Get @IDProduct = @id, @IncludeInactive = 1", ("@id", id)))[0];
        var expected = Oracle.Row(row, "Images", "Variants");
        Oracle.SameJson(reply.Body, expected).ShouldBeTrue($"Served: {reply.Body}\nExpected: {expected}");
        OpenApiContract.Load().Check("GET", "/api/v1/admin/products/{id}", 200, reply.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Shows_the_inactive_variant_that_the_public_does_not()
    {
        var id = await _data.ProductId("Pastel de chocolate");

        var admin = await ApiClient.GetAsync(database, $"/api/v1/admin/products/{id}", Administrator);
        var @public = await ApiClient.GetAsync(database, $"/api/v1/products/{id}");

        Skus(admin.Body).ShouldBe(["PC-8", "PC-12", "PC-OLD"]);
        Skus(@public.Body).ShouldBe(["PC-8", "PC-12"]);
    }

    [Fact]
    public async Task Shows_an_inactive_product_that_the_public_answers_404_to()
    {
        var id = await _data.ProductId("Pastel retirado");

        (await ApiClient.GetAsync(database, $"/api/v1/products/{id}")).Status.ShouldBe(HttpStatusCode.NotFound);
        var admin = await ApiClient.GetAsync(database, $"/api/v1/admin/products/{id}", Administrator);

        admin.Status.ShouldBe(HttpStatusCode.OK);
        admin.Body!["isActive"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    public async Task Answers_404_to_a_product_that_does_not_exist_and_400_to_a_bad_identifier()
    {
        var missing = await ApiClient.GetAsync(database, "/api/v1/admin/products/999999", Administrator);
        var invalid = await ApiClient.GetAsync(database, "/api/v1/admin/products/abc", Administrator);

        missing.Status.ShouldBe(HttpStatusCode.NotFound);
        OpenApiContract.Load().Check("GET", "/api/v1/admin/products/{id}", 404, missing.Body).ShouldBeEmpty();
        invalid.Status.ShouldBe(HttpStatusCode.BadRequest);
        OpenApiContract.Load().Check("GET", "/api/v1/admin/products/{id}", 400, invalid.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/api/v1/admin/categories")]
    [InlineData("/api/v1/admin/products")]
    [InlineData("/api/v1/admin/products/1")]
    public async Task Answers_401_without_a_token_or_with_a_bad_one_and_403_to_a_role_that_does_not_reach(string path)
    {
        var anonymous = await ApiClient.GetAsync(database, path);
        var forged = await ApiClient.GetAsync(database, path, TestTokens.Sign(secret: "another-secret-that-is-long-enough-0000000"));
        var operatorRole = await ApiClient.GetAsync(database, path, TestTokens.Sign(role: "Operator"));
        var customer = await ApiClient.GetAsync(database, path, TestTokens.Sign(role: "Customer"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        ((string)anonymous.Body!["error"]!["code"]!).ShouldBe("UNAUTHENTICATED");
        forged.Status.ShouldBe(HttpStatusCode.Unauthorized);
        ((string)forged.Body!["error"]!["code"]!).ShouldBe("TOKEN_INVALID");
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
        customer.Status.ShouldBe(HttpStatusCode.Forbidden);
        ((string)customer.Body!["error"]!["code"]!).ShouldBe("FORBIDDEN");
    }

    private static List<string> Skus(JsonNode? product) =>
        [.. product!["variants"]!.AsArray().Select(variant => (string)variant!["sku"]!)];
}
