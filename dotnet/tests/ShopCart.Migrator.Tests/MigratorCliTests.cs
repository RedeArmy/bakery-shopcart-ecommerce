using Microsoft.Data.SqlClient;
using ShopCart.Migrator.Database;
using Shouldly;

namespace ShopCart.Migrator.Tests;

public sealed class MigratorCliTests(MigratorServer server)
{
    private static readonly CancellationToken Cancel = TestContext.Current.CancellationToken;

    private sealed record Run(int Exit, string Output, string Error);

    private static async Task<Run> RunAsync(
        string command, IReadOnlyDictionary<string, string> variables, string? scripts = null, bool? azure = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var environment = new MigratorEnvironment(variables, scripts ?? Repository.File("db")) { AsAzureSqlDatabase = azure };
        var exit = await MigratorCli.RunAsync([command], environment, output, error, Cancel);
        return new Run(exit, output.ToString(), error.ToString());
    }

    private async Task<T> ScalarAsync<T>(string database, string sql)
    {
        await using var connection = new SqlConnection(server.ConnectionString(database));
        await connection.OpenAsync(Cancel);
#pragma warning disable CA2100 // sentencias constantes de la prueba
        await using var command = new SqlCommand(sql, connection);
#pragma warning restore CA2100
        return (T)(await command.ExecuteScalarAsync(Cancel));
    }

    [Fact]
    public async Task Migrates_the_repository_seeds_it_once_and_verifies_it()
    {
        var database = server.NewDatabaseName();
        var variables = server.VariablesFor(database);
        variables["DB_APP_USER"] = $"app_{database}";
        variables["DB_APP_PASSWORD"] = "Application-password-1";
        variables["SEED_DEMO_DATA"] = "true";
        variables["SEED_ADMIN_PASSWORD"] = "Administrator-password";
        variables["SEED_OPERATOR_PASSWORD"] = "Operator-password";
        variables["SEED_CUSTOMER_PASSWORD"] = "Customer-password";

        var first = await RunAsync("migrate", variables);
        var again = await RunAsync("migrate", variables);
        var seeded = await RunAsync("seed", variables);
        var verified = await RunAsync("verify", variables);

        first.Exit.ShouldBe(MigratorCli.Ok, first.Error);
        first.Output.ShouldContain("Database options applied: READ_COMMITTED_SNAPSHOT");
        first.Output.ShouldContain("60 products, 98 variants (6070 units), 4 coupons, 2 bank accounts, 2 branches");
        again.Output.ShouldContain($"{database} is up to date.");
        again.Output.ShouldContain("Demo catalogue is up to date.");
        seeded.Exit.ShouldBe(MigratorCli.Ok, seeded.Error);
        verified.Exit.ShouldBe(MigratorCli.Ok, verified.Error);
        (await ScalarAsync<int>(database, "SELECT SUM(OnHandStock) FROM dbo.Variants;")).ShouldBe(6070);
        (await ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.Users;")).ShouldBe(4);

        // La cuenta de la aplicación lee por sus roles y no puede tocar el esquema
        await using var application = new SqlConnection(server.ConnectionString(database, variables["DB_APP_USER"], variables["DB_APP_PASSWORD"]));
        await application.OpenAsync(Cancel);
        await using var read = new SqlCommand("SELECT COUNT(*) FROM dbo.Products;", application);
        (await read.ExecuteScalarAsync(Cancel)).ShouldBe(60);
        await using var alter = new SqlCommand("CREATE TABLE dbo.Intrusion (Id INT);", application);
        await Should.ThrowAsync<SqlException>(() => alter.ExecuteNonQueryAsync(Cancel));
    }

    // No hay un Azure SQL Database que probar: su camino se recorre sobre una base contenida, que admite los mismos usuarios
    // Un objeto en tempdb mientras el servidor cambia de collation puede interbloquearlo y apagarlo (TD-52)
    [Fact]
    public async Task Waiting_for_the_server_takes_nothing_from_tempdb()
    {
        var settings = MigratorSettings.From(server.VariablesFor("master"));
        await using var connection = await SqlServer.ConnectAsync(settings, "master", TextWriter.Null, Cancel);

        await using var command = new SqlCommand(
            "SELECT CAST(user_objects_alloc_page_count AS INT) FROM sys.dm_db_session_space_usage WHERE session_id = @@SPID;", connection);

        (await command.ExecuteScalarAsync(Cancel)).ShouldBe(0);
    }

    [Fact]
    public async Task In_azure_the_application_account_lives_inside_the_database_and_its_password_can_be_rotated()
    {
        var database = server.NewDatabaseName();
        await ScalarAsync<int>("master", "EXEC sys.sp_configure N'contained database authentication', 1; RECONFIGURE; SELECT 1;");
        await ScalarAsync<int>(
            "master", $"CREATE DATABASE [{database}] CONTAINMENT = PARTIAL COLLATE Latin1_General_100_CI_AS_SC; SELECT 1;");
        var variables = server.VariablesFor(database);
        var user = variables["DB_APP_USER"] = $"app_{database}";
        variables["DB_APP_PASSWORD"] = "First-'password]-1";

        var first = await RunAsync("migrate", variables, azure: true);
        var changed = new Dictionary<string, string>(variables) { ["DB_APP_PASSWORD"] = "Second-password-2" };
        var rotated = await RunAsync("migrate", changed, azure: true);

        first.Exit.ShouldBe(MigratorCli.Ok, first.Error);
        rotated.Exit.ShouldBe(MigratorCli.Ok, rotated.Error);
        (await ScalarAsync<int>("master", $"SELECT COUNT(*) FROM sys.server_principals WHERE name = N'{user}';")).ShouldBe(0);

        await using var application = new SqlConnection(server.ConnectionString(database, user, changed["DB_APP_PASSWORD"]));
        await application.OpenAsync(Cancel);
        await using var read = new SqlCommand("SELECT COUNT(*) FROM dbo.Products;", application);
        (await read.ExecuteScalarAsync(Cancel)).ShouldBe(0);
        await using var alter = new SqlCommand("CREATE TABLE dbo.Intrusion (Id INT);", application);
        await Should.ThrowAsync<SqlException>(() => alter.ExecuteNonQueryAsync(Cancel));
    }

    [Fact]
    public async Task In_azure_a_missing_database_is_reported_and_not_created()
    {
        var database = server.NewDatabaseName();

        var migrated = await RunAsync("migrate", server.VariablesFor(database), azure: true);

        migrated.Exit.ShouldBe(MigratorCli.ProblemsFound, migrated.Output);
        migrated.Error.ShouldContain("DATABASE_MISSING");
        (await ScalarAsync<int>("master", $"SELECT COUNT(*) FROM sys.databases WHERE name = N'{database}';")).ShouldBe(0);
    }

    // El ejecutor daba EXECUTE sobre el esquema cuando había procedimientos: una base ya creada lo conserva hasta que se revoca
    [Fact]
    public async Task Removes_the_execute_permission_from_an_existing_application_account()
    {
        var database = server.NewDatabaseName();
        var variables = server.VariablesFor(database);
        variables["DB_APP_USER"] = $"app_{database}";
        variables["DB_APP_PASSWORD"] = "Application-password-1";
        using var folder = new ScriptsFolder().Write("migrations", "V0001__one.sql", "SELECT 1;");
        (await RunAsync("migrate", variables, folder.Root)).Exit.ShouldBe(MigratorCli.Ok);
        await ScalarAsync<int>(database, $"GRANT EXECUTE ON SCHEMA::dbo TO [{variables["DB_APP_USER"]}]; SELECT 1;");

        var migrated = await RunAsync("migrate", variables, folder.Root);

        migrated.Exit.ShouldBe(MigratorCli.Ok, migrated.Error);
        (await ScalarAsync<int>(database, $"""
            SELECT COUNT(*) FROM sys.database_permissions
            WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'{variables["DB_APP_USER"]}') AND permission_name = N'EXECUTE';
            """)).ShouldBe(0);
    }

    [Fact]
    public async Task Refuses_a_migration_edited_after_it_was_applied()
    {
        using var folder = new ScriptsFolder().Write("migrations", "V0001__one.sql", "CREATE TABLE dbo.One (Id INT);");
        var variables = server.VariablesFor(server.NewDatabaseName());
        (await RunAsync("migrate", variables, folder.Root)).Exit.ShouldBe(MigratorCli.Ok);

        folder.Write("migrations", "V0001__one.sql", "CREATE TABLE dbo.One (Id BIGINT);");
        var verified = await RunAsync("verify", variables, folder.Root);
        var migrated = await RunAsync("migrate", variables, folder.Root);

        verified.Exit.ShouldBe(MigratorCli.ProblemsFound);
        verified.Error.ShouldContain("MIGRATION_DRIFT");
        migrated.Exit.ShouldBe(MigratorCli.ProblemsFound);
        migrated.Error.ShouldContain("MIGRATION_DRIFT");
    }

    [Fact]
    public async Task A_script_that_fails_leaves_nothing_behind_but_the_record_of_the_attempt()
    {
        var database = server.NewDatabaseName();
        var variables = server.VariablesFor(database);
        using var folder = new ScriptsFolder()
            .Write("migrations", "V0001__broken.sql", "CREATE TABLE dbo.Half (Id INT);\nGO\nSELECT * FROM dbo.DoesNotExist;");

        var failed = await RunAsync("migrate", variables, folder.Root);

        failed.Exit.ShouldBe(MigratorCli.ToolError);
        failed.Error.ShouldContain("DoesNotExist");
        (await ScalarAsync<int>(database, "SELECT COUNT(*) FROM sys.tables WHERE name = N'Half';")).ShouldBe(0);
        (await ScalarAsync<int>(database, "SELECT COUNT(*) FROM dbo.SchemaVersion WHERE IsSuccessful = 0;")).ShouldBe(1);
        (await RunAsync("verify", variables, folder.Root)).Error.ShouldContain("V0001__broken.sql is pending");
    }

    [Fact]
    public async Task Refuses_a_database_with_another_collation()
    {
        var database = server.NewDatabaseName();
        await ScalarAsync<int>("master", $"CREATE DATABASE [{database}] COLLATE SQL_Latin1_General_CP1_CI_AS; SELECT 1;");

        var migrated = await RunAsync("migrate", server.VariablesFor(database));

        migrated.Exit.ShouldBe(MigratorCli.ProblemsFound, migrated.Output);
        migrated.Error.ShouldContain("COLLATION_MISMATCH");
    }

    // Las bases creadas por el ejecutor anterior conservan filas de tipo R de los objetos que se retiraron
    [Fact]
    public async Task Ignores_the_history_of_the_retired_objects()
    {
        var database = server.NewDatabaseName();
        var variables = server.VariablesFor(database);
        using var folder = new ScriptsFolder().Write("migrations", "V0001__one.sql", "SELECT 1;");
        await RunAsync("migrate", variables, folder.Root);
        await ScalarAsync<int>(database, """
            INSERT INTO dbo.SchemaVersion (Number, Type, Description, FileName, Checksum, DurationMs, IsSuccessful)
            VALUES (101, 'R', N'x', N'R0101__SP_Orders_CreateOrder.sql', REPLICATE('0', 64), 0, 1);
            SELECT 1;
            """);

        var verified = await RunAsync("verify", variables, folder.Root);

        verified.Exit.ShouldBe(MigratorCli.Ok, verified.Error);
    }

    [Theory]
    [InlineData("seed", "false", "Set SEED_DEMO_DATA=true")]
    [InlineData("seed", "true", "is a test database")]
    public async Task Does_not_seed_by_accident(string command, string flag, string reason)
    {
        var variables = server.VariablesFor("Migrator_CI");
        variables["SEED_DEMO_DATA"] = flag;
        variables["SEED_ADMIN_PASSWORD"] = "Administrator-password";
        variables["SEED_OPERATOR_PASSWORD"] = "Operator-password";
        variables["SEED_CUSTOMER_PASSWORD"] = "Customer-password";

        var run = await RunAsync(command, variables);

        run.Exit.ShouldBe(MigratorCli.ProblemsFound);
        run.Error.ShouldContain(reason);
    }

    [Fact]
    public async Task An_unknown_command_or_a_missing_password_is_an_error_of_the_tool()
    {
        (await RunAsync("drop", server.VariablesFor("Any"))).Exit.ShouldBe(MigratorCli.ToolError);
        (await RunAsync("verify", new Dictionary<string, string>())).Error.ShouldContain("MSSQL_SA_PASSWORD");
    }
}
