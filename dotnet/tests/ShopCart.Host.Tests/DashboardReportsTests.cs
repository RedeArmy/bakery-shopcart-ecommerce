// Datos de una pastelería y nombres en español: no se revisan con el diccionario
// cspell:disable
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Los reportes del panel del administrador, <c>GET /api/v1/admin/dashboard/*</c>. Cada uno devuelve lo mismo que su procedimiento
/// <c>SP_Dashboard_*</c> con el mismo rango y el mismo «ahora», y las cifras se comprueban además a mano contra los pedidos de
/// <see cref="DashboardData"/>, para que un error que comparten el procedimiento y el código no pase desapercibido.
/// </summary>
[Trait("Category", "Database")]
public sealed class DashboardReportsTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const string Root = "/api/v1/admin/dashboard";

    private static string Administrator => TestTokens.Sign();

    private readonly DashboardData _data = new(database);

    public async ValueTask InitializeAsync() => await _data.ResetAsync();

    public async ValueTask DisposeAsync() => await _data.CleanAsync();

    /// <summary>El rango en la consulta de la API y su equivalente en los argumentos del procedimiento.</summary>
    public static TheoryData<string, string> Ranges => new()
    {
        { string.Empty, string.Empty },
        { "from=2026-03-01&to=2026-03-31", "@From = '2026-03-01', @To = '2026-03-31'" },
        { "from=2026-02-01&to=2026-04-30", "@From = '2026-02-01', @To = '2026-04-30'" },
        { "from=2026-03-25&to=2026-03-25", "@From = '2026-03-25', @To = '2026-03-25'" },
        { "from=2026-03-01&to=2026-03-01", "@From = '2026-03-01', @To = '2026-03-01'" },
        { "from=2026-03-02&to=2026-03-02", "@From = '2026-03-02', @To = '2026-03-02'" },
        { "to=2026-03-15", "@To = '2026-03-15'" },
        { "from=2026-03-10", "@From = '2026-03-10'" },
        { "from=2026-04-01&to=2026-04-01", "@From = '2026-04-01', @To = '2026-04-01'" },
        { "from=2025-01-01&to=2025-01-31", "@From = '2025-01-01', @To = '2025-01-31'" },
    };

    public static TheoryData<string, string> SalesRanges
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (var granularity in new[] { "day", "week", "month" })
            {
                foreach (var (query, arguments) in new[]
                {
                    (string.Empty, string.Empty),
                    ("from=2026-03-01&to=2026-03-31", "@From = '2026-03-01', @To = '2026-03-31'"),
                    ("from=2026-02-01&to=2026-04-30", "@From = '2026-02-01', @To = '2026-04-30'"),
                    ("from=2026-03-25&to=2026-03-25", "@From = '2026-03-25', @To = '2026-03-25'"),
                    ("to=2026-03-15", "@To = '2026-03-15'"),
                    ("from=2025-01-01&to=2025-01-31", "@From = '2025-01-01', @To = '2025-01-31'"),
                })
                {
                    cases.Add(
                        string.Join('&', new[] { query, $"granularity={granularity}" }.Where(part => part.Length > 0)),
                        string.Join(", ", new[] { arguments, $"@Granularity = '{granularity}'" }.Where(part => part.Length > 0)));
                }
            }

            return cases;
        }
    }

    private static string Url(string report, string query) => $"{Root}/{report}{(query.Length > 0 ? "?" + query : string.Empty)}";

    private static string Call(string procedure, string arguments) =>
        $"EXEC dbo.{procedure} {string.Join(", ", new[] { arguments, $"@Now = '{DashboardData.NowText}'" }.Where(part => part.Length > 0))}";

    private Task<ApiResponse> Get(string report, string query, string? token = null) =>
        ApiClient.GetAsync(database, Url(report, query), token ?? Administrator, new FixedClock(DashboardData.Now));

    private async Task<JsonNode> Ok(string report, string query)
    {
        var reply = await Get(report, query);
        reply.Status.ShouldBe(HttpStatusCode.OK, reply.Body?.ToJsonString());
        OpenApiContract.Load().Check("GET", $"{Root}/{report}", 200, reply.Body).ShouldBeEmpty();
        return reply.Body!;
    }

    private static void ShouldMatch(JsonNode actual, JsonNode expected) =>
        Oracle.SameJson(actual, expected).ShouldBeTrue($"Served: {actual.ToJsonString()}\nExpected: {expected.ToJsonString()}");

    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task The_summary_answers_what_the_stored_procedure_answers(string query, string arguments)
    {
        var body = await Ok("summary", query);

        var rows = await database.QueryAsync(Call("SP_Dashboard_Summary", arguments));
        ShouldMatch(body, Oracle.Row(rows.Single()));
    }

    [Theory]
    [MemberData(nameof(SalesRanges))]
    public async Task The_sales_by_period_answer_what_the_stored_procedure_answers(string query, string arguments)
    {
        var body = await Ok("sales", query);

        var rows = await database.QueryAsync(Call("SP_Dashboard_SalesByPeriod", arguments));
        ShouldMatch(body, Oracle.Rows(rows));
    }

    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task The_sales_by_category_answer_what_the_stored_procedure_answers(string query, string arguments)
    {
        var body = await Ok("sales-by-category", query);

        var rows = await database.QueryAsync(Call("SP_Dashboard_SalesByCategory", arguments));
        ShouldMatch(body, Oracle.Rows(rows));
    }

    [Theory]
    [MemberData(nameof(Ranges))]
    public async Task The_top_products_answer_what_the_stored_procedure_answers(string query, string arguments)
    {
        var body = await Ok("top-products", query);

        var rows = await database.QueryAsync(Call("SP_Dashboard_TopProducts", arguments));
        ShouldMatch(body, Oracle.Rows(rows));
    }

    [Theory]
    [InlineData("limit=1", "@Top = 1", 1)]
    [InlineData("from=2026-03-01&to=2026-03-31&limit=2", "@From = '2026-03-01', @To = '2026-03-31', @Top = 2", 2)]
    [InlineData("limit=50", "@Top = 50", 50)]
    public async Task The_top_products_keep_the_best_ones_up_to_the_limit(string query, string arguments, int limit)
    {
        var body = await Ok("top-products", query);

        body.AsArray().Count.ShouldBeLessThanOrEqualTo(limit);
        var rows = await database.QueryAsync(Call("SP_Dashboard_TopProducts", arguments));
        ShouldMatch(body, Oracle.Rows(rows));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("size=2", "@PageSize = 2")]
    [InlineData("size=2&page=2", "@PageSize = 2, @PageNumber = 2")]
    [InlineData("size=2&page=9", "@PageSize = 2, @PageNumber = 9")]
    [InlineData("size=100", "@PageSize = 100")]
    public async Task The_abandoned_carts_answer_what_the_stored_procedure_answers(string query, string arguments)
    {
        var body = await Ok("abandoned-carts", query);

        var rows = await database.QueryAsync(Call("SP_Dashboard_AbandonedCarts", arguments));
        ShouldMatch(body["items"]!, Oracle.Rows(rows));
        var all = await database.QueryAsync(Call("SP_Dashboard_AbandonedCarts", "@PageSize = 100"));
        body["total"]!.GetValue<int>().ShouldBe(all.Count);
    }

    [Fact]
    public async Task The_summary_adds_what_was_paid_and_not_cancelled_and_takes_the_returns_off()
    {
        var body = await Ok("summary", "from=2026-03-01&to=2026-03-31");

        // Nueve pedidos: quedan fuera el cancelado, el sin pagar, el del 1 de abril (hora de Guatemala) y el de febrero
        body["orders"]!.GetValue<int>().ShouldBe(9);
        ((string)body["gross"]!).ShouldBe("762.01");
        ((string)body["returned"]!).ShouldBe("114.00");
        ((string)body["net"]!).ShouldBe("648.01");
        // 648.01 entre 9 pedidos son 72.0011…: se redondea al centavo
        ((string)body["averageTicket"]!).ShouldBe("72.00");
        ((string)body["fromDate"]!).ShouldBe("2026-03-01");
        ((string)body["toDate"]!).ShouldBe("2026-03-31");
        body["pendingPaymentOrders"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(1);
        body["depositsUnderReview"]!.GetValue<int>().ShouldBe(1);
        body["abandonedCarts"]!.GetValue<int>().ShouldBe(5);
    }

    [Fact]
    public async Task The_summary_without_dates_covers_the_last_30_days_of_Guatemala_up_to_today()
    {
        var body = await Ok("summary", string.Empty);

        ((string)body["fromDate"]!).ShouldBe("2026-03-02");
        ((string)body["toDate"]!).ShouldBe("2026-03-31");
        // El pedido de las 23:59:59.999 del 31 de marzo en Guatemala entra, el del 1 de abril a medianoche no
        body["orders"]!.GetValue<int>().ShouldBe(8);
    }

    [Fact]
    public async Task A_day_starts_at_midnight_in_Guatemala_not_at_midnight_in_UTC()
    {
        var first = await Ok("summary", "from=2026-03-01&to=2026-03-01");
        var second = await Ok("summary", "from=2026-03-02&to=2026-03-02");

        // 05:59:59.999 UTC es todavía el 1 de marzo; las 06:00:00 UTC ya son el 2
        first["orders"]!.GetValue<int>().ShouldBe(1);
        ((string)first["gross"]!).ShouldBe("100.00");
        second["orders"]!.GetValue<int>().ShouldBe(1);
        ((string)second["gross"]!).ShouldBe("260.50");
    }

    [Fact]
    public async Task The_sales_have_a_point_for_every_period_with_zeros_where_nothing_sold_and_weeks_start_on_Monday()
    {
        var days = await Ok("sales", "from=2026-03-23&to=2026-03-27");
        var weeks = await Ok("sales", "from=2026-03-01&to=2026-03-31&granularity=week");
        var months = await Ok("sales", "from=2026-01-15&to=2026-04-02&granularity=month");

        days.AsArray().Select(point => (string)point!["periodStart"]!)
            .ShouldBe(["2026-03-23", "2026-03-24", "2026-03-25", "2026-03-26", "2026-03-27"]);
        days[0]!["orders"]!.GetValue<int>().ShouldBe(0);
        ((string)days[0]!["gross"]!).ShouldBe("0.00");
        ((string)days[0]!["averageTicket"]!).ShouldBe("0.00");
        // Dos pedidos de 10.01 y 10.00: el promedio es 10.005 y a mitad-par queda en 10.00
        days[2]!["orders"]!.GetValue<int>().ShouldBe(2);
        ((string)days[2]!["net"]!).ShouldBe("20.01");
        ((string)days[2]!["averageTicket"]!).ShouldBe("10.00");

        // El domingo 1 de marzo pertenece a la semana del lunes 23 de febrero
        weeks.AsArray().Select(point => (string)point!["periodStart"]!)
            .ShouldBe(["2026-02-23", "2026-03-02", "2026-03-09", "2026-03-16", "2026-03-23", "2026-03-30"]);
        months.AsArray().Select(point => (string)point!["periodStart"]!)
            .ShouldBe(["2026-01-01", "2026-02-01", "2026-03-01", "2026-04-01"]);
        ((string)months[1]!["gross"]!).ShouldBe("100.00");
    }

    [Fact]
    public async Task The_sales_by_category_use_the_category_of_the_line_and_add_up_to_the_net_of_the_range()
    {
        var categories = await Ok("sales-by-category", "from=2026-03-01&to=2026-03-31");
        var summary = await Ok("summary", "from=2026-03-01&to=2026-03-31");

        var byName = categories.AsArray().ToDictionary(item => (string)item!["categoryName"]!, item => item!);
        // El pastel pequeño se vendió en una línea con la categoría de galletas: cuenta ahí y no en la de su producto
        ((string)byName["DT Galletas"]["net"]!).ShouldBe("98.01");
        byName["DT Galletas"]["orders"]!.GetValue<int>().ShouldBe(5);
        byName["DT Galletas"]["units"]!.GetValue<int>().ShouldBe(11);
        ((string)byName["DT Pasteles"]["net"]!).ShouldBe("550.00");
        byName["DT Pasteles"]["orders"]!.GetValue<int>().ShouldBe(6);
        categories.AsArray().Select(item => (string)item!["categoryName"]!).ToList().IndexOf("DT Pasteles")
            .ShouldBeLessThan(categories.AsArray().Select(item => (string)item!["categoryName"]!).ToList().IndexOf("DT Galletas"));
        var sum = categories.AsArray().Sum(item => decimal.Parse((string)item!["net"]!, System.Globalization.CultureInfo.InvariantCulture));
        sum.ShouldBe(decimal.Parse((string)summary["net"]!, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task The_top_products_rank_by_units_minus_returned_and_leave_out_the_ones_returned_whole()
    {
        var products = await Ok("top-products", "from=2026-03-01&to=2026-03-31");

        var names = products.AsArray().Select(item => (string)item!["productName"]!).ToList();
        names.ShouldBe(["DT Galleta de avena", "DT Pastel de chocolate"]);
        products.AsArray().Select(item => item!["position"]!.GetValue<int>()).ShouldBe([1, 2]);
        products[0]!["units"]!.GetValue<int>().ShouldBe(10);
        ((string)products[0]!["net"]!).ShouldBe("48.01");
        products[1]!["units"]!.GetValue<int>().ShouldBe(7);
        ((string)products[1]!["net"]!).ShouldBe("600.00");
        names.ShouldNotContain("DT Pastel devuelto");
    }

    [Fact]
    public async Task The_abandoned_carts_list_the_most_valuable_first_and_count_the_clock_hours_that_changed()
    {
        var body = await Ok("abandoned-carts", string.Empty);

        var items = body["items"]!.AsArray();
        // Las de más valor primero; con el mismo valor, la más reciente. Quedan fuera la que tuvo actividad después del límite, la
        // convertida en pedido y la que no tiene productos
        items.Select(cart => (string)cart!["estimated"]!).ShouldBe(["200.00", "100.00", "100.00", "64.00", "3.50"]);
        ((string)items[0]!["customerName"]!).ShouldBe("Ana Pérez");
        ((string)items[0]!["customerEmail"]!).ShouldBe("ana@dashboard.test");
        items[0]!["itemCount"]!.GetValue<int>().ShouldBe(2);
        ((string)items[0]!["lastActivityAt"]!).ShouldBe("2026-03-30T18:00:00.000Z");
        items[0]!["idleHours"]!.GetValue<int>().ShouldBe(24);
        // Un visitante aparece sin nombre ni correo
        items[1]!["idUser"].ShouldBeNull();
        items[1]!["customerName"].ShouldBeNull();
        ((string)items[2]!["customerName"]!).ShouldBe("Eva Ruiz");
        items[3]!["itemCount"]!.GetValue<int>().ShouldBe(5);
        items[3]!["idleHours"]!.GetValue<int>().ShouldBe(56);
        // 24 horas y un milisegundo de inactividad cruzan 25 cambios de hora del reloj, que es lo que contaba DATEDIFF
        items[4]!["idleHours"]!.GetValue<int>().ShouldBe(25);
        body["total"]!.GetValue<int>().ShouldBe(5);
    }

    [Theory]
    [InlineData("48")]
    [InlineData("0")]
    [InlineData("abc")]
    public async Task The_abandonment_threshold_comes_from_the_configuration_and_falls_back_to_24_hours(string hours)
    {
        await database.ExecuteAsync($"UPDATE dbo.Configuration SET SettingValue = N'{hours}' WHERE SettingKey = N'AbandonedCartHours'");
        try
        {
            var carts = await Ok("abandoned-carts", string.Empty);
            var summary = await Ok("summary", string.Empty);

            ShouldMatch(carts["items"]!, Oracle.Rows(await database.QueryAsync(Call("SP_Dashboard_AbandonedCarts", string.Empty))));
            summary["abandonedCarts"]!.GetValue<int>().ShouldBe(carts["total"]!.GetValue<int>());
        }
        finally
        {
            await database.ExecuteAsync("UPDATE dbo.Configuration SET SettingValue = N'24' WHERE SettingKey = N'AbandonedCartHours'");
        }
    }

    [Theory]
    [InlineData("summary", "from=2026-03-05&to=2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    [InlineData("summary", "from=2010-01-01&to=2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    [InlineData("summary", "from=2026-04-01", "From must not be after To and the range cannot exceed ten years.")]
    [InlineData("sales-by-category", "from=2026-03-05&to=2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    [InlineData("top-products", "from=2010-01-01&to=2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    [InlineData("sales", "from=2026-03-05&to=2026-03-01", "From must not be after To.")]
    [InlineData("sales", "from=2025-01-01&to=2026-03-31", "The range has more than 400 periods; use a coarser granularity or a shorter range.")]
    [InlineData("sales", "from=2018-01-01&to=2026-03-31&granularity=week", "The range has more than 400 periods; use a coarser granularity or a shorter range.")]
    public async Task A_range_the_procedures_refuse_answers_400_with_the_same_message(string report, string query, string message)
    {
        var reply = await Get(report, query);
        var procedure = report switch
        {
            "summary" => "SP_Dashboard_Summary",
            "sales" => "SP_Dashboard_SalesByPeriod",
            "sales-by-category" => "SP_Dashboard_SalesByCategory",
            _ => "SP_Dashboard_TopProducts",
        };

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("INVALID_PARAMETER");
        ((string)reply.Body["error"]!["message"]!).ShouldBe(message);
        OpenApiContract.Load().Check("GET", $"{Root}/{report}", 400, reply.Body).ShouldBeEmpty();
        // Y es la que lanza el procedimiento con esas mismas fechas
        var arguments = string.Join(", ", query.Split('&').Select(part => part.Split('=')).Where(pair => pair[0] != "granularity")
            .Select(pair => $"@{char.ToUpperInvariant(pair[0][0])}{pair[0][1..]} = '{pair[1]}'")
            .Concat(query.Contains("granularity=week", StringComparison.Ordinal) ? ["@Granularity = 'week'"] : []));
        var thrown = await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => database.QueryAsync(Call(procedure, arguments)));
        thrown.Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("summary", "from=2026-02-30", "from")]
    [InlineData("summary", "to=ayer", "to")]
    [InlineData("summary", "from=2026-3-1", "from")]
    [InlineData("summary", "from=", "from")]
    [InlineData("sales", "granularity=year", "granularity")]
    [InlineData("sales", "granularity=", "granularity")]
    [InlineData("sales-by-category", "to=2026-13-01", "to")]
    [InlineData("top-products", "limit=0", "limit")]
    [InlineData("top-products", "limit=51", "limit")]
    [InlineData("top-products", "limit=abc", "limit")]
    [InlineData("abandoned-carts", "page=0", "page")]
    [InlineData("abandoned-carts", "size=101", "size")]
    public async Task A_parameter_that_does_not_fit_answers_400_with_the_error_of_the_contract(string report, string query, string field)
    {
        var reply = await Get(report, query);

        reply.Status.ShouldBe(HttpStatusCode.BadRequest);
        ((string)reply.Body!["error"]!["code"]!).ShouldBe("VALIDATION_ERROR");
        reply.Body["error"]!["details"]!.AsArray().Select(issue => (string)issue!["path"]!).ShouldContain(field);
        OpenApiContract.Load().Check("GET", $"{Root}/{report}", 400, reply.Body).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("summary")]
    [InlineData("sales")]
    [InlineData("sales-by-category")]
    [InlineData("top-products")]
    [InlineData("abandoned-carts")]
    public async Task Every_report_asks_for_a_token_and_for_the_administrator_role(string report)
    {
        var anonymous = await ApiClient.GetAsync(database, Url(report, string.Empty));
        var forged = await ApiClient.GetAsync(database, Url(report, string.Empty), TestTokens.Sign(secret: "another-secret-that-is-long-enough-0000000"));
        var operatorRole = await ApiClient.GetAsync(database, Url(report, string.Empty), TestTokens.Sign(role: "Operator"));

        ((string)anonymous.Body!["error"]!["code"]!).ShouldBe("UNAUTHENTICATED");
        ((string)forged.Body!["error"]!["code"]!).ShouldBe("TOKEN_INVALID");
        operatorRole.Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Limits_the_reports_to_30_a_minute_for_each_account_and_not_for_the_whole_address()
    {
        await using var factory = new DatabaseApiFactory(database.ConnectionString);
        using var client = factory.CreateClient();

        async Task<HttpResponseMessage> Ask(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Url("summary", string.Empty));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        var first = TestTokens.Sign(subject: "7");
        var other = TestTokens.Sign(subject: "8");
        HttpResponseMessage last = new();
        for (var count = 1; count <= 30; count++)
        {
            last = await Ask(first);
            last.StatusCode.ShouldBe(HttpStatusCode.OK, $"request {count}");
        }

        last.Headers.GetValues("RateLimit-Limit").Single().ShouldBe("30");
        var rejected = await Ask(first);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await Ask(other)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
