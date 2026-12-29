// Los datos de estas pruebas son productos y categorías de una pastelería, en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Contrato de <c>GET /api/v1/products/{id}</c>: la ficha de un producto con sus imágenes y variantes.</summary>
[Trait("Category", "Database")]
public sealed class GetProductTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private readonly CatalogueData _data = new(database);

    public async ValueTask InitializeAsync() => await _data.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData("Pastel de chocolate")]
    [InlineData("Galleta de avena")]
    [InlineData("Pan dulce 100% casero")]
    [InlineData("Cupcake navideño")]
    public async Task Responds_what_the_stored_procedure_responds_for_the_same_product(string name)
    {
        var id = await _data.ProductId(name);

        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{id}");

        response.Status.ShouldBe(HttpStatusCode.OK);
        var row = (await database.QueryAsync("EXEC dbo.SP_Products_Get @IDProduct = @id, @IncludeInactive = 0", ("@id", id)))[0];
        var expected = Oracle.Row(row, "Images", "Variants");
        Oracle.SameJson(response.Body, expected).ShouldBeTrue($"Served: {response.Body}\nExpected: {expected}");
    }

    [Fact]
    public async Task Sorts_the_images_with_the_primary_first_and_hides_the_inactive_variants()
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{await _data.ProductId("Pastel de chocolate")}");

        response.Body!["images"]!.AsArray().Select(image => (string)image!["url"]!).ShouldBe(["/img/choco-1.jpg", "/img/choco-2.jpg"]);
        response.Body["variants"]!.AsArray().Select(variant => (string)variant!["sku"]!).ShouldBe(["PC-8", "PC-12"]);
    }

    [Fact]
    public async Task Measures_the_packagings_that_share_a_stock_in_packs_and_units()
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{await _data.ProductId("Galleta de avena")}");

        // 54 unidades con 4 reservadas: quedan 50 libres, es decir 50 piezas, 8 bolsas de 6 (sobran 2) o 4 docenas (sobran 2)
        var variants = response.Body!["variants"]!.AsArray().ToDictionary(variant => (string)variant!["sku"]!, variant => variant!);
        variants["GA-1"]["available"]!.GetValue<int>().ShouldBe(50);
        variants["GA-6"]["available"]!.GetValue<int>().ShouldBe(8);
        variants["GA-12"]["available"]!.GetValue<int>().ShouldBe(4);
        variants["GA-6"]["onHandStock"]!.GetValue<int>().ShouldBe(54);
        variants["GA-6"]["onHandPacks"]!.GetValue<int>().ShouldBe(9);
        variants["GA-6"]["looseUnits"]!.GetValue<int>().ShouldBe(0);
        variants["GA-12"]["looseUnits"]!.GetValue<int>().ShouldBe(6);
        variants["GA-6"]["idStockHolder"]!.GetValue<int>().ShouldBe(variants["GA-1"]["idVariant"]!.GetValue<int>());
    }

    [Fact]
    public async Task Sends_the_prices_as_text_with_two_decimals_and_leaves_out_the_attributes_a_variant_does_not_have()
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{await _data.ProductId("Galleta de avena")}");

        var single = response.Body!["variants"]!.AsArray().Single(variant => (string)variant!["sku"]! == "GA-1")!.AsObject();
        single["price"]!.GetValueKind().ToString().ShouldBe("String");
        ((string)single["price"]!).ShouldBe("3.50");
        single.ContainsKey("attributes").ShouldBeFalse();
    }

    [Fact]
    public async Task Sorts_the_attributes_of_a_variant_by_name()
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{await _data.ProductId("Pastel de chocolate")}");

        var attributes = response.Body!["variants"]![0]!["attributes"]!.AsArray();
        attributes.Select(attribute => (string)attribute!["name"]!).ShouldBe(["Sabor", "Tamaño"]);
    }

    [Theory]
    [InlineData("999999")]
    public async Task Answers_not_found_with_the_error_of_the_contract_for_an_unknown_product(string id)
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{id}");

        response.Status.ShouldBe(HttpStatusCode.NotFound);
        ErrorOf(response).ShouldBe("NOT_FOUND");
        OpenApiContract.Load().Check("GET", $"/api/v1/products/{id}", 404, response.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Answers_not_found_for_an_inactive_product()
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{await _data.ProductId("Pastel retirado")}");

        response.Status.ShouldBe(HttpStatusCode.NotFound);
        ErrorOf(response).ShouldBe("NOT_FOUND");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("1.5")]
    public async Task Answers_a_validation_error_for_an_identifier_that_is_not_a_positive_integer(string id)
    {
        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{id}");

        response.Status.ShouldBe(HttpStatusCode.BadRequest);
        ErrorOf(response).ShouldBe("VALIDATION_ERROR");
        ((string)response.Body!["error"]!["details"]![0]!["path"]!).ShouldBe("id");
        OpenApiContract.Load().Check("GET", $"/api/v1/products/{id}", 400, response.Body).ShouldBeEmpty();
    }

    [Fact]
    public async Task Carries_the_request_id_of_the_edge_in_the_error()
    {
        var response = await ApiClient.GetAsync(database, "/api/v1/products/999999");

        response.RequestId.ShouldNotBeNullOrEmpty();
        ((string)response.Body!["error"]!["requestId"]!).ShouldBe(response.RequestId);
    }

    [Fact]
    public async Task Fulfils_the_openapi_contract()
    {
        var id = await _data.ProductId("Pastel de chocolate");

        var response = await ApiClient.GetAsync(database, $"/api/v1/products/{id}");

        OpenApiContract.Load().Check("GET", $"/api/v1/products/{id}", (int)response.Status, response.Body).ShouldBeEmpty();
    }

    private static string ErrorOf(ApiResponse response) => (string)response.Body!["error"]!["code"]!;
}
