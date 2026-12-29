using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary><c>GET /api/v1/admin/system/*</c>: la versión del sistema y los descuadres, con lo que daban sus procedimientos.</summary>
[Trait("Category", "Database")]
public sealed class SystemRoutesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Version = "/api/v1/admin/system/version";
    private const string Reconciliation = "/api/v1/admin/system/reconciliation";

    [Fact]
    public async Task The_version_names_the_application_the_schema_and_the_current_objects()
    {
        await database.ExecuteAsync("""
            INSERT INTO dbo.ObjectVersions (ObjectName, ObjectType, Version, Checksum, DefinitionChecksum, IDSchemaVersion, Change, IsCurrent)
            VALUES (N'VW_Example', 'V', '1.0', REPLICATE('0', 64), REPLICATE('0', 64), (SELECT MAX(IDSchemaVersion) FROM dbo.SchemaVersion), 'Added', 0),
                   (N'VW_Example', 'V', '1.1', REPLICATE('1', 64), REPLICATE('1', 64), (SELECT MAX(IDSchemaVersion) FROM dbo.SchemaVersion), 'Modified', 1)
            """);
        try
        {
            var reply = await ApiClient.GetAsync(database, Version, TestTokens.Sign());

            reply.Status.ShouldBe(HttpStatusCode.OK, reply.Body?.ToJsonString());
            OpenApiContract.Load().Check("GET", Version, 200, reply.Body).ShouldBeEmpty();
            ((string)reply.Body!["app"]!).ShouldBe("0.1.0");
            ((int)reply.Body["schemaVersion"]!).ShouldBe(DatabaseScripts.MigrationNumbers().Max());
            var current = reply.Body["objects"]!.AsArray().ShouldHaveSingleItem()!;
            ((string)current["objectType"]!).ShouldBe("V");
            ((string)current["version"]!).ShouldBe("1.1");
        }
        finally
        {
            await database.ExecuteAsync("DELETE FROM dbo.ObjectVersions WHERE ObjectName = N'VW_Example'");
        }
    }

    [Theory]
    [InlineData("SELECT Number, Type, IsSuccessful FROM dbo.SchemaVersion")]
    [InlineData("SELECT ObjectName, ObjectType, Version, Change, IsCurrent FROM dbo.ObjectVersions")]
    public async Task The_application_account_reads_the_versions(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("SELECT Checksum FROM dbo.ObjectVersions")]
    [InlineData("DELETE FROM dbo.SchemaVersion")]
    public async Task The_application_account_neither_reads_more_nor_writes_them(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull();

    [Fact]
    public async Task The_reconciliation_answers_what_the_stored_procedure_answers_up_to_the_limit()
    {
        await database.ExecuteAsync("""
            INSERT INTO dbo.Categories (Name) VALUES (N'Reconciliation');
            INSERT INTO dbo.Products (IDCategory, Name) VALUES (SCOPE_IDENTITY(), N'Reconciliation');
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, OnHandStock)
            VALUES (SCOPE_IDENTITY(), N'REC-1', 10, 5), (SCOPE_IDENTITY(), N'REC-2', 10, 7);
            """);

        var all = await ApiClient.GetAsync(database, Reconciliation, TestTokens.Sign());
        var one = await ApiClient.GetAsync(database, $"{Reconciliation}?limit=1", TestTokens.Sign());

        OpenApiContract.Load().Check("GET", Reconciliation, 200, all.Body).ShouldBeEmpty();
        var expected = Oracle.Rows(await database.QueryAsync("EXEC dbo.SP_Reconciliation_List @Limit = 100"));
        expected.AsArray().Count.ShouldBeGreaterThan(1);
        Oracle.SameJson(all.Body!, expected).ShouldBeTrue($"Served: {all.Body!.ToJsonString()}\nExpected: {expected.ToJsonString()}");
        one.Body!.AsArray().Count.ShouldBe(1);
        JsonNode.DeepEquals(one.Body.AsArray()[0], all.Body.AsArray()[0]).ShouldBeTrue();
    }

    [Theory]
    [InlineData("/api/v1/admin/nothing")]
    [InlineData("/api/v2/admin/system/version")]
    public async Task A_route_of_the_api_that_does_not_exist_answers_with_the_error_of_the_contract(string path)
    {
        var reply = await ApiClient.GetAsync(database, path, TestTokens.Sign());

        reply.Status.ShouldBe(HttpStatusCode.NotFound);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("ROUTE_NOT_FOUND");
        ((string)reply.Body["error"]!["requestId"]!).ShouldBe(reply.RequestId);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("501")]
    public async Task A_limit_out_of_range_answers_400(string limit)
    {
        var reply = await ApiClient.GetAsync(database, $"{Reconciliation}?limit={limit}", TestTokens.Sign());

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(Version)]
    [InlineData(Reconciliation)]
    public async Task The_system_routes_ask_for_the_administrator(string path)
    {
        var anonymous = await ApiClient.GetAsync(database, path);
        var operatorRole = await ApiClient.GetAsync(database, path, TestTokens.Sign(role: "Operator"));

        anonymous.Status.ShouldBe(HttpStatusCode.Unauthorized);
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
    }
}
