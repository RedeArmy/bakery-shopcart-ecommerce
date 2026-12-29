// Los datos de estas pruebas son productos y categorías de una pastelería, en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>Contrato de <c>GET /api/v1/categories</c>: el árbol de categorías activas.</summary>
[Trait("Category", "Database")]
public sealed class ListCategoriesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/categories";

    private readonly CatalogueData _data = new(database);

    public async ValueTask InitializeAsync() => await _data.SeedAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Builds_the_tree_and_keeps_an_active_child_of_an_inactive_parent_as_a_root()
    {
        var response = await ApiClient.GetAsync(database, Path);

        response.Status.ShouldBe(HttpStatusCode.OK);
        var roots = response.Body!.AsArray();
        // Por nombre; "Navidad" es raíz porque su padre "Temporada" está desactivado y no aparece
        roots.Select(root => (string)root!["name"]!).ShouldBe(["Galletas", "Navidad", "Pasteles"]);
        var pasteles = roots.Single(root => (string)root!["name"]! == "Pasteles")!;
        pasteles["children"]!.AsArray().Select(child => (string)child!["name"]!).ShouldBe(["Pasteles de boda"]);
        pasteles["children"]![0]!["idParentCategory"]!.GetValue<int>().ShouldBe(await _data.CategoryId("Pasteles"));
        roots.Single(root => (string)root!["name"]! == "Navidad")!["idParentCategory"]!.GetValue<int>()
            .ShouldBe(await _data.CategoryId("Temporada"));
    }

    [Fact]
    public async Task Counts_only_the_active_products_of_each_category()
    {
        var response = await ApiClient.GetAsync(database, Path);

        var counts = Flatten(response.Body!).ToDictionary(node => (string)node["name"]!, node => (int)node["activeProducts"]!);
        // Pasteles: solo "Pastel sin presentaciones" está activo (cuenta aunque no tenga variantes); "Pastel retirado" está desactivado
        counts["Pasteles de boda"].ShouldBe(1);
        counts["Galletas"].ShouldBe(2);
        counts["Navidad"].ShouldBe(1);
        counts["Pasteles"].ShouldBe(1);
    }

    [Fact]
    public async Task Responds_what_the_stored_procedure_responds_for_the_same_data()
    {
        var response = await ApiClient.GetAsync(database, Path);

        var flat = Oracle.Rows((await database.QueryAsync("EXEC dbo.SP_Categories_List @IncludeInactive = 0")));
        var served = Flatten(response.Body!).Select(Detach).ToList();
        Oracle.SameJson(new JsonArray([.. served.Select(item => (JsonNode?)item)]), flat).ShouldBeTrue("The tree, flattened, must carry the rows of SP_Categories_List in the same order");
    }

    [Fact]
    public async Task Fulfils_the_openapi_contract()
    {
        var response = await ApiClient.GetAsync(database, Path);

        OpenApiContract.Load().Check("GET", Path, (int)response.Status, response.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Categories")]
    [InlineData("Products")]
    [InlineData("ProductImages")]
    [InlineData("Variants")]
    [InlineData("Attributes")]
    [InlineData("VariantAttributes")]
    public async Task The_application_account_reads_the_tables_of_the_catalogue(string table)
    {
        (await database.AsApplicationAsync($"SELECT COUNT(*) FROM dbo.{table}")).ShouldBeNull();
    }

    [Fact]
    public async Task The_application_account_still_cannot_write_the_catalogue_or_read_other_tables()
    {
        (await database.AsApplicationAsync("DELETE FROM dbo.Products")).ShouldNotBeNull();
        (await database.AsApplicationAsync("SELECT COUNT(*) FROM dbo.Users")).ShouldNotBeNull();
    }

    [Fact]
    public async Task Answers_an_empty_list_when_there_are_no_categories()
    {
        await _data.ResetAsync();

        var response = await ApiClient.GetAsync(database, Path);

        response.Status.ShouldBe(HttpStatusCode.OK);
        response.Body!.AsArray().ShouldBeEmpty();
    }

    /// <summary>Recorre el árbol en el orden de la lista plana que lo originó: por nombre, no por profundidad.</summary>
    private static IEnumerable<JsonNode> Flatten(JsonNode tree) =>
        tree.AsArray().SelectMany(node => new[] { node! }.Concat(Flatten(node!["children"]!))).OrderBy(node => (string)node["name"]!, StringComparer.Ordinal);

    private static JsonObject Detach(JsonNode node)
    {
        var copy = node.DeepClone().AsObject();
        copy.Remove("children");
        return copy;
    }
}
