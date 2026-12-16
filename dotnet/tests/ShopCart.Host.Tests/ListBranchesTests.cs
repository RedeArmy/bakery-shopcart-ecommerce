using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Contrato de <c>GET /api/v1/branches</c> (fase 1 del plan de .NET). Tres garantías sobre el mismo endpoint:
/// cumple el esquema <c>Branch</c> de openapi.yaml, responde lo mismo que el procedimiento que reemplaza, y la cuenta de la
/// aplicación puede leerlo sin poder tocar nada más.
/// </summary>
[Trait("Category", "Database")]
public sealed class ListBranchesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Path = "/api/v1/branches";

    public async ValueTask InitializeAsync() =>
        await database.ExecuteAsync("DELETE FROM dbo.Orders; DELETE FROM dbo.Branches;");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Responds_what_the_stored_procedure_responds_for_the_same_data()
    {
        await Seed();

        var (status, body) = await Get();

        status.ShouldBe(HttpStatusCode.OK);
        body.ToJsonString().ShouldBe(await ProcedureAnswer());
    }

    [Fact]
    public async Task Lists_only_the_active_branches_ordered_by_name_and_then_by_id()
    {
        await Seed();

        var (_, body) = await Get();

        body.AsArray().Select(branch => (string)branch!["name"]!).ShouldBe(["Antigua", "Centro", "Zona 10"]);
    }

    [Fact]
    public async Task Counts_the_orders_that_still_wait_to_be_picked_up_or_delivered()
    {
        await Seed();

        var (_, body) = await Get();

        var openOrders = body.AsArray().ToDictionary(branch => (string)branch!["name"]!, branch => (int)branch!["openOrders"]!);
        // Centro: pendiente de pago, pagado, en preparación y despachado cuentan; entregado y cancelado no
        openOrders.ShouldBe(new Dictionary<string, int> { ["Antigua"] = 0, ["Centro"] = 4, ["Zona 10"] = 1 });
    }

    [Fact]
    public async Task Keeps_a_missing_phone_and_opening_hours_as_null_and_not_as_absent_fields()
    {
        await Seed();

        var (_, body) = await Get();

        var alamos = body.AsArray().Single(branch => (string)branch!["name"]! == "Antigua")!.AsObject();
        alamos.ContainsKey("phone").ShouldBeTrue();
        alamos["phone"].ShouldBeNull();
        alamos["openingHours"].ShouldBeNull();
    }

    [Fact]
    public async Task Answers_an_empty_list_when_no_branch_is_active()
    {
        var (status, body) = await Get();

        status.ShouldBe(HttpStatusCode.OK);
        body.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Fulfils_the_openapi_contract()
    {
        await Seed();

        var (status, body) = await Get();

        OpenApiContract.Load().Check("GET", Path, (int)status, body).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_contract_check_rejects_a_response_that_breaks_it()
    {
        // Sin esta prueba, un verificador que acepta cualquier cuerpo daría por buena una respuesta rota
        var broken = JsonNode.Parse("""[{"idBranch":"1","name":"Centro","isActive":true}]""");

        var problems = OpenApiContract.Load().Check("GET", Path, 200, broken);

        problems.ShouldContain("$[0].idBranch should be integer but is String");
        problems.ShouldContain("$[0].line1 is required and missing");
    }

    [Fact]
    public async Task The_application_account_reads_branches_and_orders_and_nothing_else()
    {
        await Seed();

        (await AsApplication("SELECT COUNT(*) FROM dbo.Branches")).ShouldBeNull();
        (await AsApplication("SELECT COUNT(*) FROM dbo.Orders")).ShouldBeNull();
        (await AsApplication("SELECT COUNT(*) FROM dbo.Users")).ShouldNotBeNull();
        (await AsApplication("DELETE FROM dbo.Branches")).ShouldNotBeNull();
    }

    private async Task<(HttpStatusCode Status, JsonNode Body)> Get()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync(Path, TestContext.Current.CancellationToken);
        return (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonNode>(TestContext.Current.CancellationToken))!);
    }

    /// <summary>El procedimiento que reemplaza este endpoint, con las claves en camelCase como las sirve Express.</summary>
    private async Task<string> ProcedureAnswer()
    {
        var rows = await database.QueryAsync("EXEC dbo.SP_Branches_List @IncludeInactive = 0");
        var answer = new JsonArray();
        foreach (var row in rows)
        {
            answer.Add(new JsonObject
            {
                ["idBranch"] = JsonValue.Create(row["IDBranch"]),
                ["name"] = JsonValue.Create(row["Name"]),
                ["line1"] = JsonValue.Create(row["Line1"]),
                ["municipality"] = JsonValue.Create(row["Municipality"]),
                ["department"] = JsonValue.Create(row["Department"]),
                ["phone"] = JsonValue.Create(row["Phone"]),
                ["openingHours"] = JsonValue.Create(row["OpeningHours"]),
                ["isActive"] = JsonValue.Create(row["IsActive"]),
                ["openOrders"] = JsonValue.Create(row["OpenOrders"]),
            });
        }

        return answer.ToJsonString();
    }

    /// <summary>Devuelve null si la sentencia se ejecuta y un texto con el error si la base la rechaza.</summary>
    private async Task<string?> AsApplication(string statement)
    {
        try
        {
            await database.ExecuteAsync($"EXECUTE AS USER = 'shopcart_app'; {statement}; REVERT;");
            return null;
        }
        catch (Microsoft.Data.SqlClient.SqlException exception)
        {
            await database.ExecuteAsync("IF USER_NAME() <> 'dbo' REVERT;");
            return exception.Message;
        }
    }

    private async Task Seed()
    {
        // Datos de sucursales reales de Guatemala, en español: no se revisan con el diccionario
        // cspell:disable
        await database.ExecuteAsync("""
            INSERT INTO dbo.Branches (Name, Line1, Municipality, Department, Phone, OpeningHours, IsActive) VALUES
              (N'Zona 10', N'6a Avenida 12-34', N'Guatemala', N'Guatemala', N'22223333', N'Lunes a sábado de 8:00 a 18:00', 1),
              (N'Centro', N'5a Calle 1-10', N'Guatemala', N'Guatemala', N'22224444', NULL, 1),
              (N'Antigua', N'Calzada Roosevelt 3-20', N'Mixco', N'Guatemala', NULL, NULL, 1),
              (N'Cerrada', N'Avenida Elena 1-1', N'Guatemala', N'Guatemala', NULL, NULL, 0);
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'branches.fixture@shopcart.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
              VALUES (1, N'branches.fixture@shopcart.test', N'not-a-real-hash', N'Branches Fixture');
            """);
        // cspell:enable
        var centro = await BranchId("Centro");
        var zona = await BranchId("Zona 10");
        // Un pedido por estado en Centro (1 a 6) y uno pagado en Zona 10; los estados 5 y 6 ya no esperan a nadie
        for (var statusId = 1; statusId <= 6; statusId++)
        {
            await Order(centro, statusId);
        }

        await Order(zona, 2);
    }

    private async Task<int> BranchId(string name) =>
        Convert.ToInt32(
            (await database.QueryAsync($"SELECT IDBranch FROM dbo.Branches WHERE Name = N'{name}' AND IsActive = 1"))[0]["IDBranch"],
            CultureInfo.InvariantCulture);

    private static int OrderSequence;

    private async Task Order(int branchId, int statusId)
    {
        var number = Interlocked.Increment(ref OrderSequence);
        // Recogida en sucursal (sin dirección de entrega); salvo pendiente (1) y cancelado (6), cada estado lleva fecha de pago
        var paidAt = statusId is 1 or 6 ? "NULL" : "SYSUTCDATETIME()";
        await database.ExecuteAsync($"""
            INSERT INTO dbo.Orders (OrderNumber, IDUser, IDOrderStatus, RequestedDeliveryDate, Subtotal, Discount, Shipping, Total,
                                    TaxableBase, Vat, PaidAt, FulfilmentType, IDBranch, PickupBranchName, PickupBranchAddress)
            SELECT N'PED-TEST-{number:D6}', IDUser, {statusId}, CAST(SYSUTCDATETIME() AS DATE), 112, 0, 0, 112, 100, 12, {paidAt},
                   N'Pickup', {branchId}, b.Name, b.Line1
            FROM dbo.Users AS u CROSS JOIN dbo.Branches AS b
            WHERE u.Email = N'branches.fixture@shopcart.test' AND b.IDBranch = {branchId};
            """);
    }
}
