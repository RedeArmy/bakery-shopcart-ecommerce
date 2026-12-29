// Nombres y correos de prueba en español: no se revisan con el diccionario
// cspell:disable
using System.Globalization;
using System.Text;
using ShopCart.Pricing.Domain;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Las reglas de precios en C# dan, al centavo, lo mismo que las funciones de SQL (<c>FU_Cart_Totals</c>,
/// <c>FU_Coupons_DiscountCalculation</c>, <c>FU_Coupons_Status</c>, <c>FU_Coupons_Rejection</c> y <c>FU_Money_VatIncluded</c>), con
/// carritos y cupones al azar de una semilla fija. Mientras la creación del pedido siga en SQL las funciones son la referencia.
/// </summary>
[Trait("Category", "Database")]
public sealed class PricingParityTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>, IAsyncLifetime
{
    private const int Scenarios = 400;
    private const string Clock = "2030-06-01T12:00:00";
    private static readonly DateTime Now = new(2030, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

    // Lo que crean estas pruebas se llama PRUEBAPRECIO o "Prueba precio"; sus pedidos, PRE-n
    private const string Cleanup = """
        DECLARE @coupons TABLE (IDCoupon INT PRIMARY KEY);
        INSERT @coupons SELECT IDCoupon FROM dbo.Coupons WHERE Code LIKE N'PRUEBAPRECIO%';
        DELETE FROM dbo.CouponUsages WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Orders WHERE OrderNumber LIKE N'PRE-%';
        UPDATE dbo.Carts SET IDCoupon = NULL WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.CartItems WHERE IDCart IN (SELECT IDCart FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@precios.test'));
        DELETE FROM dbo.Carts WHERE IDUser IN (SELECT IDUser FROM dbo.Users WHERE Email LIKE N'%@precios.test');
        DELETE FROM dbo.Coupons WHERE IDCoupon IN (SELECT IDCoupon FROM @coupons);
        DELETE FROM dbo.Variants WHERE SKU LIKE N'PRUEBAPRECIO%';
        DELETE FROM dbo.Products WHERE Name LIKE N'Prueba precio%';
        DELETE c FROM dbo.Categories AS c WHERE c.Name LIKE N'Prueba precio%' AND NOT EXISTS (SELECT 1 FROM dbo.Categories AS k WHERE k.IDParentCategory = c.IDCategory);
        DELETE c FROM dbo.Categories AS c WHERE c.Name LIKE N'Prueba precio%' AND NOT EXISTS (SELECT 1 FROM dbo.Categories AS k WHERE k.IDParentCategory = c.IDCategory);
        DELETE c FROM dbo.Categories AS c WHERE c.Name LIKE N'Prueba precio%' AND NOT EXISTS (SELECT 1 FROM dbo.Categories AS k WHERE k.IDParentCategory = c.IDCategory);
        """;

    // Los precios incluyen los difíciles: un centavo, tercios, terminaciones en 5 y montos grandes
    private static readonly decimal[] Prices = [0.01m, 0.33m, 0.99m, 1.00m, 2.50m, 7.35m, 13.37m, 33.33m, 45.45m, 99.99m, 125.00m, 1234.56m];

    private readonly Dictionary<int, long> _variantCents = [];
    private readonly Dictionary<int, int> _variantCategory = [];
    private readonly Dictionary<int, CouponTerms> _coupons = [];
    private readonly Dictionary<int, int?> _couponCategory = [];
    private string? _vatBefore;
    private int _customer;
    private int _cart;

    // Qué categorías cubre un cupón de cada una: la raíz y sus descendientes. Escrito aquí a propósito, sin leer la base
    private static readonly Dictionary<int, int[]> Covers = new()
    {
        [0] = [0, 1, 2],
        [1] = [1, 2],
        [2] = [2],
        [3] = [3],
    };

    private readonly List<int> _categoryIds = [];

    public async ValueTask InitializeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        _vatBefore = (await database.QueryAsync("SELECT SettingValue AS V FROM dbo.Configuration WHERE SettingKey = N'VatRate'")).SingleOrDefault()?["V"] as string;
        await database.ExecuteAsync("""
            IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Email = N'cliente@precios.test')
              INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (1, N'cliente@precios.test', N'x', N'Cliente de precios');
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba precio raiz');
            INSERT INTO dbo.Categories (Name, IDParentCategory) SELECT N'Prueba precio hija', IDCategory FROM dbo.Categories WHERE Name = N'Prueba precio raiz';
            INSERT INTO dbo.Categories (Name, IDParentCategory) SELECT N'Prueba precio nieta', IDCategory FROM dbo.Categories WHERE Name = N'Prueba precio hija';
            INSERT INTO dbo.Categories (Name) VALUES (N'Prueba precio otra');
            """);
        _customer = (int)(await database.QueryAsync("SELECT IDUser AS Id FROM dbo.Users WHERE Email = N'cliente@precios.test'"))[0]["Id"]!;
        foreach (var name in new[] { "raiz", "hija", "nieta", "otra" })
        {
            _categoryIds.Add((int)(await database.QueryAsync($"SELECT IDCategory AS Id FROM dbo.Categories WHERE Name = N'Prueba precio {name}'"))[0]["Id"]!);
        }

        for (var i = 0; i < Prices.Length; i++)
        {
            var category = i % _categoryIds.Count;
            var id = (int)(await database.QueryAsync($"""
                INSERT INTO dbo.Products (IDCategory, Name) VALUES ({_categoryIds[category]}, N'Prueba precio {i}');
                INSERT INTO dbo.Variants (IDProduct, SKU, Price) VALUES (SCOPE_IDENTITY(), N'PRUEBAPRECIO{i}', {Prices[i].ToString(CultureInfo.InvariantCulture)});
                SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
                """))[0]["Id"]!;
            _variantCents[id] = (long)(Prices[i] * 100);
            _variantCategory[id] = category;
        }

        await SeedCouponsAsync();
        _cart = (int)(await database.QueryAsync($"""
            INSERT INTO dbo.Carts (IDUser, Status) VALUES ({_customer}, N'Active');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """))[0]["Id"]!;
    }

    public async ValueTask DisposeAsync()
    {
        await database.ExecuteAsync(Cleanup);
        await database.ExecuteAsync(_vatBefore is null
            ? "DELETE FROM dbo.Configuration WHERE SettingKey = N'VatRate'"
            : $"UPDATE dbo.Configuration SET SettingValue = N'{_vatBefore}' WHERE SettingKey = N'VatRate'");
    }

    private async Task SeedCouponsAsync()
    {
        var random = new Random(20261221);
        var types = new[] { CouponType.Percentage, CouponType.FixedAmount };
        var percentages = new[] { 0.01m, 5m, 12.5m, 33.33m, 50m, 99.99m, 100m };
        var fixeds = new[] { 0.01m, 1m, 5m, 33.33m, 100m, 5000m, 100000m };
        for (var i = 0; i < 18; i++)
        {
            var type = types[i % 2];
            var value = type == CouponType.Percentage ? percentages[random.Next(percentages.Length)] : fixeds[random.Next(fixeds.Length)];
            var minimum = new[] { 0m, 0m, 10m, 100m, 1000m }[random.Next(5)];
            int? category = random.Next(3) == 0 ? null : random.Next(_categoryIds.Count);
            var active = random.Next(8) != 0;
            var (starts, ends) = random.Next(8) switch
            {
                0 => ("2031-01-01", "2031-12-31"), // no empezó
                1 => ("2020-01-01", "2020-12-31"), // venció
                _ => ("2030-01-01", "2030-12-31"),
            };
            int? total = random.Next(5) == 0 ? 3 : null;
            var used = total is null ? 0 : random.Next(0, 4);
            var id = (int)(await database.QueryAsync($"""
                INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, IDCategory, IsActive)
                VALUES (N'PRUEBAPRECIO{i}', N'{type}', {value.ToString(CultureInfo.InvariantCulture)}, {minimum.ToString(CultureInfo.InvariantCulture)},
                        '{starts}', '{ends}', {total?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, {(category is null ? "NULL" : _categoryIds[category.Value].ToString(CultureInfo.InvariantCulture))}, {(active ? 1 : 0)});
                DECLARE @id INT = SCOPE_IDENTITY();
                UPDATE dbo.Coupons SET UsageCount = {used} WHERE IDCoupon = @id;
                SELECT @id AS Id;
                """))[0]["Id"]!;
            _coupons[id] = new CouponTerms(
                type,
                (long)(value * 100),
                (long)(minimum * 100),
                active,
                DateTime.Parse(starts, CultureInfo.InvariantCulture),
                DateTime.Parse(ends, CultureInfo.InvariantCulture),
                total,
                used,
                null);
            _couponCategory[id] = category;
        }
    }

    private async Task SetVatAsync(int rate) =>
        await database.ExecuteAsync($"""
            IF EXISTS (SELECT 1 FROM dbo.Configuration WHERE SettingKey = N'VatRate') UPDATE dbo.Configuration SET SettingValue = N'{rate}' WHERE SettingKey = N'VatRate';
            ELSE INSERT INTO dbo.Configuration (SettingKey, SettingValue) VALUES (N'VatRate', N'{rate}');
            """);

    [Fact]
    public async Task The_totals_and_the_split_of_the_discount_match_the_sql_functions_to_the_cent()
    {
        var random = new Random(20261222);
        var variants = _variantCents.Keys.ToArray();
        var couponIds = _coupons.Keys.ToArray();
        var rates = new[] { 12, 12, 12, 0, 7, 19, 100 };
        var withDiscount = 0;
        var reasons = new HashSet<CouponReason>();

        for (var scenario = 0; scenario < Scenarios; scenario++)
        {
            var rate = rates[random.Next(rates.Length)];
            await SetVatAsync(rate);
            var chosen = variants.OrderBy(_ => random.Next()).Take(random.Next(0, 9)).ToArray();
            var quantities = chosen.Select(_ => random.Next(4) == 0 ? random.Next(1, 100) : random.Next(1, 6)).ToArray();
            int? couponId = random.Next(5) == 0 ? null : couponIds[random.Next(couponIds.Length)];

            var values = string.Join(",", chosen.Select((variant, index) => $"({_cart},{variant},{quantities[index]})"));
            await database.ExecuteAsync($"""
                DELETE FROM dbo.CartItems WHERE IDCart = {_cart};
                {(chosen.Length == 0 ? string.Empty : $"INSERT INTO dbo.CartItems (IDCart, IDVariant, Quantity) VALUES {values};")}
                UPDATE dbo.Carts SET IDCoupon = {couponId?.ToString(CultureInfo.InvariantCulture) ?? "NULL"} WHERE IDCart = {_cart};
                """);

            var items = (await database.QueryAsync($"SELECT IDCartItem AS Id, IDVariant AS Variant, Quantity AS Quantity FROM dbo.CartItems WHERE IDCart = {_cart}"))
                .Select(row => (Id: (int)row["Id"]!, Variant: (int)row["Variant"]!, Quantity: (int)row["Quantity"]!))
                .ToList();
            var coupon = couponId is { } id ? _coupons[id] : null;
            var covered = couponId is { } cid && _couponCategory[cid] is { } root ? Covers[root] : null;
            var lines = items
                .Select(item => new PricedLine(
                    item.Id,
                    _variantCents[item.Variant],
                    item.Quantity,
                    covered is null || covered.Contains(_variantCategory[item.Variant])))
                .ToList();

            var expected = CartPricing.Price(lines, coupon, 0, rate, Now);
            var actual = (await database.QueryAsync($"SELECT * FROM dbo.FU_Cart_Totals({_cart}, '{Clock}')"))[0];
            var context = $"scenario {scenario}: coupon {couponId}, rate {rate}, lines {string.Join(";", lines.Select(l => $"{l.Id}:{l.UnitCents}x{l.Quantity}{(l.IsEligible ? "e" : string.Empty)}"))}";

            ((long)actual["SubtotalCents"]!).ShouldBe(expected.SubtotalCents, context);
            ((long)actual["DiscountCents"]!).ShouldBe(expected.DiscountCents, context);
            ((long)actual["TotalCents"]!).ShouldBe(expected.TotalCents, context);
            ((long)actual["VatCents"]!).ShouldBe(expected.VatCents, context);
            ((long)actual["BaseCents"]!).ShouldBe(expected.BaseCents, context);
            (actual["CouponReason"] as string).ShouldBe(expected.CouponReason?.ToString(), context);

            if (coupon is not null)
            {
                var allocation = CartPricing.Allocate(lines, coupon);
                var perLine = (await database.QueryAsync($"SELECT IDCartItem AS Id, DiscountCents AS Discount FROM dbo.FU_Coupons_DiscountCalculation({_cart}, {couponId})"))
                    .ToDictionary(row => (int)row["Id"]!, row => (long)row["Discount"]!);
                perLine.Count.ShouldBe(allocation.Lines.Count, context);
                foreach (var line in allocation.Lines)
                {
                    perLine[line.Id].ShouldBe(line.DiscountCents, $"{context}, line {line.Id}");
                }

                allocation.Lines.Sum(line => line.DiscountCents).ShouldBe(allocation.TotalCents, context);
            }

            if (expected.DiscountCents > 0)
            {
                withDiscount++;
            }

            if (expected.CouponReason is { } reason)
            {
                reasons.Add(reason);
            }
        }

        // La muestra tiene que ejercitar el descuento y varias razones, o la prueba no demuestra nada
        withDiscount.ShouldBeGreaterThan(Scenarios / 5);
        reasons.Count.ShouldBeGreaterThanOrEqualTo(5);
    }

    [Fact]
    public async Task The_status_of_a_coupon_matches_the_sql_function_for_every_amount_and_moment()
    {
        var amounts = new long[] { 0, 1, 999, 1000, 1001, 9999, 10000, 99999, 100000, 100001, 5_000_000 };
        var moments = new[] { "2020-06-01T00:00:00", "2030-01-01T00:00:00", "2030-01-01T00:00:00.001", "2030-06-01T12:00:00", "2030-12-31T00:00:00", "2030-12-31T00:00:00.001", "2031-06-01T00:00:00" };
        foreach (var (id, coupon) in _coupons)
        {
            var rows = await database.QueryAsync($"""
                SELECT e.E AS Eligible, CAST(n.N AS NVARCHAR(30)) AS Moment, s.Reason AS Reason
                FROM (VALUES {string.Join(",", amounts.Select(a => $"(CAST({a} AS BIGINT))"))}) AS e (E)
                CROSS JOIN (VALUES {string.Join(",", moments.Select(m => $"(CAST('{m}' AS DATETIME2(3)))"))}) AS n (N)
                CROSS APPLY dbo.FU_Coupons_Status({id}, {_customer}, e.E, n.N) AS s
                """);
            rows.Count.ShouldBe(amounts.Length * moments.Length);
            foreach (var row in rows)
            {
                var moment = DateTime.Parse((string)row["Moment"]!, CultureInfo.InvariantCulture);
                var expected = CouponRules.StatusOf(coupon, 0, (long)row["Eligible"]!, moment).ToString();
                (row["Reason"] as string).ShouldBe(expected, $"coupon {id}, amount {row["Eligible"]}, moment {row["Moment"]}");
            }
        }
    }

    [Fact]
    public async Task The_limit_per_customer_counts_the_uses_that_were_not_voided_like_the_sql_function_does()
    {
        var id = (int)(await database.QueryAsync("""
            INSERT INTO dbo.Coupons (Code, Type, Value, StartsAt, EndsAt, PerCustomerUsageLimit)
            VALUES (N'PRUEBAPRECIOLIMITE', N'FixedAmount', 5.00, '2030-01-01', '2030-12-31', 2);
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """))[0]["Id"]!;
        var terms = new CouponTerms(CouponType.FixedAmount, 500, 0, true, new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), new DateTime(2030, 12, 31, 0, 0, 0, DateTimeKind.Unspecified), null, 0, 2);

        async Task<string> StatusAsync() =>
            (string)(await database.QueryAsync($"SELECT Reason AS R FROM dbo.FU_Coupons_Status({id}, {_customer}, 1000, '{Clock}')"))[0]["R"]!;

        async Task UseAsync(int order, bool voided) =>
            await database.ExecuteAsync($"""
                INSERT dbo.Orders (OrderNumber, IDUser, IDOrderStatus, IDCoupon, DeliveryRecipient, DeliveryPhone, DeliveryLine1, DeliveryMunicipality, DeliveryDepartment,
                                   RequestedDeliveryDate, Subtotal, Discount, Shipping, Total, TaxableBase, Vat)
                VALUES (N'PRE-{order}', {_customer}, 1, {id}, N'Ana', N'55555555', N'6a avenida', N'Guatemala', N'Guatemala', '2030-01-01', 0, 0, 0, 0, 0, 0);
                INSERT dbo.CouponUsages (IDCoupon, IDUser, IDOrder, DiscountAmount, IsVoided)
                VALUES ({id}, {_customer}, SCOPE_IDENTITY(), 5.00, {(voided ? 1 : 0)});
                """);

        (await StatusAsync()).ShouldBe(CouponRules.StatusOf(terms, 0, 1000, Now).ToString());
        await UseAsync(1, voided: false);
        (await StatusAsync()).ShouldBe(CouponRules.StatusOf(terms, 1, 1000, Now).ToString());
        await UseAsync(2, voided: true);
        (await StatusAsync()).ShouldBe("Valid");
        await UseAsync(3, voided: false);
        (await StatusAsync()).ShouldBe(CouponRules.StatusOf(terms, 2, 1000, Now).ToString());
        (await StatusAsync()).ShouldBe("PerCustomerLimit");
    }

    [Fact]
    public async Task The_rejections_match_the_sql_function_in_code_status_and_text()
    {
        var numbers = new Dictionary<int, int> { [50404] = 404, [50409] = 409, [50422] = 422 };
        foreach (var reason in Enum.GetValues<CouponReason>())
        {
            var rows = await database.QueryAsync($"SELECT ErrorNumber AS N, Message AS M FROM dbo.FU_Coupons_Rejection('{reason}')");
            var rejection = CouponRules.RejectionOf(reason);
            if (rejection is null)
            {
                rows.ShouldBeEmpty(reason.ToString());
                continue;
            }

            rows.Count.ShouldBe(1, reason.ToString());
            numbers[(int)rows[0]["N"]!].ShouldBe(rejection.Status, reason.ToString());
            ((string)rows[0]["M"]!).ShouldBe($"{rejection.Code}: {rejection.Message}", reason.ToString());
        }
    }

    [Fact]
    public async Task The_vat_included_in_a_total_matches_the_sql_function_for_many_totals_and_rates()
    {
        var random = new Random(20261223);
        var totals = Enumerable.Range(0, 400).Select(_ => (long)random.Next(0, 5_000_000)).Concat([0L, 1L, 5L, 6L, 112L, 113L, 999_999_999L]).ToArray();
        var rates = new[] { 0, 1, 7, 12, 19, 100 };
        var query = new StringBuilder("SELECT t.T AS Total, r.R AS Rate, v.VatCents AS Vat, v.BaseCents AS Base FROM (VALUES ");
        query.Append(string.Join(",", totals.Select(t => $"(CAST({t} AS BIGINT))")));
        query.Append(") AS t (T) CROSS JOIN (VALUES ").Append(string.Join(",", rates.Select(r => $"({r})")));
        query.Append(") AS r (R) CROSS APPLY dbo.FU_Money_VatIncluded(t.T, r.R) AS v");

        var rows = await database.QueryAsync(query.ToString());

        rows.Count.ShouldBe(totals.Length * rates.Length);
        foreach (var row in rows)
        {
            var total = (long)row["Total"]!;
            var rate = (int)row["Rate"]!;
            var vat = CartPricing.VatIncludedIn(total, rate);
            ((long)row["Vat"]!).ShouldBe(vat, $"total {total}, rate {rate}");
            ((long)row["Base"]!).ShouldBe(total - vat, $"total {total}, rate {rate}");
        }
    }
}
