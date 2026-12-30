using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using ShopCart.Migrator.Database;

namespace ShopCart.Migrator.Seeding;

internal sealed record DemoSummary
{
    public int Categories { get; set; }
    public int Products { get; set; }
    public int Variants { get; set; }
    public int Units { get; set; }
    public int Coupons { get; set; }
    public int BankAccounts { get; set; }
    public int Branches { get; set; }

    public bool IsEmpty => Categories + Products + Variants + Coupons + BankAccounts + Branches == 0;
}

/// <summary>
/// Crea lo que falte del catálogo, los cupones, las cuentas bancarias y las sucursales de demostración. Cada paso mira antes si el dato
/// existe, así que repetirlo no cambia nada; las existencias entran solo al crear la variante y dejan su movimiento en el libro.
/// </summary>
internal sealed class DemoCatalogue(SqlConnection connection, DateTime now, CancellationToken cancellationToken)
{
    private readonly DemoSummary _summary = new();

    public async Task<DemoSummary> SeedAsync()
    {
        var actor = await IdAsync(Command("SELECT IDUser FROM dbo.Users WHERE Email = @email;").With("@email", SqlDbType.NVarChar, DemoAccounts.AdminEmail, 256))
            ?? throw new MigrationException("DEMO_ACCOUNTS_MISSING", $"The demo catalogue needs the account {DemoAccounts.AdminEmail}: create the demo accounts first.");

        var categories = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var category in DemoCatalogueData.Categories)
        {
            categories[category.Name] = await CategoryAsync(category, actor);
        }

        foreach (var coupon in DemoCatalogueData.Coupons)
        {
            await CouponAsync(coupon, coupon.Category is null ? null : categories[coupon.Category]);
        }

        foreach (var account in DemoCatalogueData.BankAccounts)
        {
            await BankAccountAsync(account);
        }

        foreach (var branch in DemoCatalogueData.Branches)
        {
            await BranchAsync(branch);
        }

        return _summary;
    }

    private async Task<int> CategoryAsync(DemoCategory category, int actor)
    {
        var id = await IdAsync(Command("SELECT IDCategory FROM dbo.Categories WHERE Name = @name;").With("@name", SqlDbType.NVarChar, category.Name, 80));
        if (id is null)
        {
            id = await InsertAsync(Command("INSERT INTO dbo.Categories (Name, Description) VALUES (@name, @description); SELECT CAST(SCOPE_IDENTITY() AS INT);")
                .With("@name", SqlDbType.NVarChar, category.Name, 80)
                .With("@description", SqlDbType.NVarChar, category.Description, 300));
            _summary.Categories++;
        }

        foreach (var product in category.Products)
        {
            await ProductAsync(id.Value, product, actor);
        }

        return id.Value;
    }

    private async Task ProductAsync(int category, DemoProduct product, int actor)
    {
        var id = await IdAsync(Command("SELECT IDProduct FROM dbo.Products WHERE IDCategory = @category AND Name = @name;")
            .With("@category", SqlDbType.Int, category)
            .With("@name", SqlDbType.NVarChar, product.Name, 150));
        if (id is null)
        {
            id = await InsertAsync(Command("""
                INSERT INTO dbo.Products (IDCategory, Name, Description, LeadTimeDays) VALUES (@category, @name, @description, @leadTimeDays);
                SELECT CAST(SCOPE_IDENTITY() AS INT);
                """)
                .With("@category", SqlDbType.Int, category)
                .With("@name", SqlDbType.NVarChar, product.Name, 150)
                .With("@description", SqlDbType.NVarChar, product.Description, 1000)
                .With("@leadTimeDays", SqlDbType.TinyInt, product.LeadTimeDays));
            _summary.Products++;
        }

        foreach (var variant in product.Variants)
        {
            await VariantAsync(id.Value, variant, actor);
        }
    }

    // La variante y sus atributos van en una transacción: una a medias no se completaría, porque la siguiente corrida la halla por su SKU.
    // Los importes viajan como texto y se convierten en SQL a DECIMAL(18,2)
    private async Task VariantAsync(int product, DemoVariant variant, int actor)
    {
        if (await IdAsync(Command("SELECT IDVariant FROM dbo.Variants WHERE SKU = @sku;").With("@sku", SqlDbType.NVarChar, variant.Sku, 40)) is not null)
        {
            return;
        }

        var id = await InsertAsync(Command("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            -- A packaging that shares the stock draws it from the variant that holds it, which is created first
            DECLARE @IDStockVariant INT = (SELECT IDVariant FROM dbo.Variants WHERE SKU = @StockSku);
            INSERT INTO dbo.Variants (IDProduct, SKU, Price, UnitsPerPack, IDStockVariant)
            VALUES (@IDProduct, @SKU, CAST(@PriceText AS DECIMAL(18,2)), @UnitsPerPack, @IDStockVariant);
            DECLARE @IDVariant INT = SCOPE_IDENTITY();

            DECLARE @Parsed TABLE (Name NVARCHAR(40), Value NVARCHAR(60));
            INSERT INTO @Parsed (Name, Value)
            SELECT Name, Value FROM OPENJSON(@Attributes) WITH (Name NVARCHAR(40) '$.name', Value NVARCHAR(60) '$.value');
            INSERT INTO dbo.Attributes (Name)
            SELECT p.Name FROM @Parsed AS p WHERE NOT EXISTS (SELECT 1 FROM dbo.Attributes AS a WHERE a.Name = p.Name);
            INSERT INTO dbo.VariantAttributes (IDVariant, IDAttribute, Value)
            SELECT @IDVariant, a.IDAttribute, p.Value FROM @Parsed AS p JOIN dbo.Attributes AS a ON a.Name = p.Name;

            COMMIT TRANSACTION;
            SELECT @IDVariant;
            """)
            .With("@IDProduct", SqlDbType.Int, product)
            .With("@SKU", SqlDbType.NVarChar, variant.Sku, 40)
            .With("@PriceText", SqlDbType.VarChar, variant.Price, 20)
            .With("@Attributes", SqlDbType.NVarChar, Attributes(variant), -1)
            .With("@UnitsPerPack", SqlDbType.Int, variant.UnitsPerPack)
            .With("@StockSku", SqlDbType.NVarChar, variant.SharesStockWith, 40));
        _summary.Variants++;

        if (variant.Stock > 0)
        {
            await RegisterStockAsync(actor, id, variant.Stock);
            _summary.Units += variant.Stock;
        }
    }

    public static string Attributes(DemoVariant variant)
    {
        List<Dictionary<string, string>> attributes = [new() { ["name"] = DemoCatalogueData.AttributeSize, ["value"] = variant.Size }];
        if (variant.Flavour is not null)
        {
            attributes.Add(new() { ["name"] = DemoCatalogueData.AttributeFlavour, ["value"] = variant.Flavour });
        }

        return JsonSerializer.Serialize(attributes);
    }

    // La entrada va al titular de la existencia y deja su movimiento, como la registra el backend
    private async Task RegisterStockAsync(int actor, int variant, int quantity)
    {
        await using var command = Command("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DECLARE @IDHolder INT = (SELECT IDStockHolder FROM dbo.Variants WHERE IDVariant = @IDVariant);
            UPDATE dbo.Variants SET OnHandStock = OnHandStock + @Quantity WHERE IDVariant = @IDHolder;
            INSERT INTO dbo.InventoryMovements (IDVariant, IDInventoryMovementType, Quantity, ResultingBalance, Reason, IDUser)
            SELECT @IDHolder, 1, @Quantity, OnHandStock, @Reason, @IDActor FROM dbo.Variants WHERE IDVariant = @IDHolder;
            COMMIT TRANSACTION;
            """)
            .With("@IDActor", SqlDbType.Int, actor)
            .With("@IDVariant", SqlDbType.Int, variant)
            .With("@Quantity", SqlDbType.Int, quantity)
            .With("@Reason", SqlDbType.NVarChar, DemoCatalogueData.StockReason, 250);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task CouponAsync(DemoCoupon coupon, int? category)
    {
        if (await IdAsync(Command("SELECT IDCoupon FROM dbo.Coupons WHERE Code = @code;").With("@code", SqlDbType.NVarChar, coupon.Code, 30)) is not null)
        {
            return;
        }

        await using var command = Command("""
            INSERT INTO dbo.Coupons (Code, Type, Value, MinimumAmount, StartsAt, EndsAt, TotalUsageLimit, PerCustomerUsageLimit, IDCategory)
            VALUES (@Code, @Type, CAST(@ValueText AS DECIMAL(18,2)), CAST(@MinimumText AS DECIMAL(18,2)), @StartsAt, @EndsAt,
                    @TotalUsageLimit, @PerCustomerUsageLimit, @IDCategory);
            """)
            .With("@Code", SqlDbType.NVarChar, coupon.Code, 30)
            .With("@Type", SqlDbType.NVarChar, coupon.Type, 12)
            .With("@ValueText", SqlDbType.VarChar, coupon.Value, 20)
            .With("@MinimumText", SqlDbType.VarChar, coupon.MinimumAmount, 20)
            .With("@StartsAt", SqlDbType.DateTime2, now.AddDays(coupon.StartsInDays))
            .With("@EndsAt", SqlDbType.DateTime2, now.AddDays(coupon.EndsInDays))
            .With("@TotalUsageLimit", SqlDbType.Int, coupon.TotalUsageLimit)
            .With("@PerCustomerUsageLimit", SqlDbType.Int, coupon.PerCustomerUsageLimit)
            .With("@IDCategory", SqlDbType.Int, category);
        await command.ExecuteNonQueryAsync(cancellationToken);
        _summary.Coupons++;
    }

    private async Task BankAccountAsync(DemoBankAccount account)
    {
        var existing = Command("SELECT IDBankAccount FROM dbo.BankAccounts WHERE BankName = @bank AND AccountNumber = @number;")
            .With("@bank", SqlDbType.NVarChar, account.BankName, 80)
            .With("@number", SqlDbType.NVarChar, account.AccountNumber, 30);
        if (await IdAsync(existing) is not null)
        {
            return;
        }

        await using var command = Command("INSERT INTO dbo.BankAccounts (BankName, AccountType, AccountNumber, HolderName, Instructions) VALUES (@bank, @type, @number, @holder, @instructions);")
            .With("@bank", SqlDbType.NVarChar, account.BankName, 80)
            .With("@type", SqlDbType.NVarChar, account.AccountType, 12)
            .With("@number", SqlDbType.NVarChar, account.AccountNumber, 30)
            .With("@holder", SqlDbType.NVarChar, account.HolderName, 120)
            .With("@instructions", SqlDbType.NVarChar, account.Instructions, 300);
        await command.ExecuteNonQueryAsync(cancellationToken);
        _summary.BankAccounts++;
    }

    private async Task BranchAsync(DemoBranch branch)
    {
        var existing = Command("SELECT IDBranch FROM dbo.Branches WHERE Name = @name AND IsActive = 1;").With("@name", SqlDbType.NVarChar, branch.Name, 80);
        if (await IdAsync(existing) is not null)
        {
            return;
        }

        await using var command = Command("""
            INSERT INTO dbo.Branches (Name, Line1, Municipality, Department, Phone, OpeningHours)
            VALUES (@name, @line1, @municipality, @department, @phone, @openingHours);
            """)
            .With("@name", SqlDbType.NVarChar, branch.Name, 80)
            .With("@line1", SqlDbType.NVarChar, branch.Line1, 200)
            .With("@municipality", SqlDbType.NVarChar, branch.Municipality, 80)
            .With("@department", SqlDbType.NVarChar, branch.Department, 80)
            .With("@phone", SqlDbType.NVarChar, branch.Phone, 20)
            .With("@openingHours", SqlDbType.NVarChar, branch.OpeningHours, 200);
        await command.ExecuteNonQueryAsync(cancellationToken);
        _summary.Branches++;
    }

    private SqlCommand Command(string sql) => SqlServer.Command(connection, sql);

    // Se queda con el comando: lo libera al terminar
    private async Task<int?> IdAsync(SqlCommand command)
    {
        await using (command)
        {
            return await command.ExecuteScalarAsync(cancellationToken) as int?;
        }
    }

    private async Task<int> InsertAsync(SqlCommand command) =>
        await IdAsync(command) ?? throw new MigrationException("DEMO_INSERT_FAILED", "The insert of a demo record returned no identifier.");
}
