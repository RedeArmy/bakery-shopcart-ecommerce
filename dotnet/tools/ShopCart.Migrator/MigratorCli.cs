using Microsoft.Data.SqlClient;
using ShopCart.Migrator.Database;
using ShopCart.Migrator.Scripts;
using ShopCart.Migrator.Seeding;

namespace ShopCart.Migrator;

internal static class MigratorCli
{
    public const int Ok = 0;
    public const int ProblemsFound = 1;
    public const int ToolError = 2;

    public static async Task<int> RunAsync(
        IReadOnlyList<string> args, MigratorEnvironment environment, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            var command = args.Count > 0 ? args[0] : string.Empty;
            if (command is not ("migrate" or "verify" or "seed"))
            {
                await error.WriteLineAsync("Usage: ShopCart.Migrator <migrate|verify|seed>");
                return ToolError;
            }

            var settings = MigratorSettings.From(environment.Variables);
            return command switch
            {
                "migrate" => await MigrateAsync(settings, environment, output, cancellationToken),
                "verify" => await VerifyAsync(settings, environment.ScriptsRoot, output, error, cancellationToken),
                _ => await SeedAsync(settings, output, error, cancellationToken),
            };
        }
        catch (MigrationException refused)
        {
            // Un cambio rechazado es un problema de los scripts o de la base, no de la herramienta
            await error.WriteLineAsync($"{refused.Code}: {refused.Message}");
            return ProblemsFound;
        }
        catch (Exception failure) when (failure is ConfigurationException or SqlException or InvalidOperationException or IOException)
        {
            await error.WriteLineAsync(failure.Message);
            return ToolError;
        }
    }

    private static async Task<int> MigrateAsync(
        MigratorSettings settings, MigratorEnvironment environment, TextWriter output, CancellationToken cancellationToken)
    {
        var scripts = ScriptFile.Discover(environment.ScriptsRoot);
        bool azure;
        await using (var master = await SqlServer.ConnectAsync(settings, "master", output, cancellationToken))
        {
            azure = environment.AsAzureSqlDatabase ?? await SqlServer.IsAzureSqlDatabaseAsync(master, cancellationToken);
            var options = await ProjectDatabase.PrepareAsync(master, settings.Database, azure, cancellationToken);
            if (options.Count > 0)
            {
                await output.WriteLineAsync($"Database options applied: {string.Join(", ", options)}.");
            }
        }

        await using var database = await SqlServer.ConnectAsync(settings, settings.Database, output, cancellationToken);
        await ProjectDatabase.EnforceCollationAsync(database, settings.Database, output, cancellationToken);
        await MigrationHistory.AcquireLockAsync(database, cancellationToken);
        await MigrationHistory.EnsureTablesAsync(database, cancellationToken);

        var pending = MigrationPlan.Pending(scripts, await MigrationHistory.AppliedAsync(database, cancellationToken));
        foreach (var script in pending)
        {
            await MigrationHistory.ApplyAsync(database, script, cancellationToken);
            await output.WriteLineAsync($"Applied {script.FileName}");
        }

        // El login se alinea después de migrar: así ya existen los roles
        if (settings.AppLogin is { } login)
        {
            if (azure)
            {
                await ProjectDatabase.ProvisionContainedUserAsync(database, login, cancellationToken);
            }
            else
            {
                await using var master = await SqlServer.ConnectAsync(settings, "master", output, cancellationToken);
                await ProjectDatabase.ProvisionLoginAsync(master, database, login, cancellationToken);
            }

            await output.WriteLineAsync($"Application login {login.User} is up to date.");
        }

        if (settings.Seed is { } passwords)
        {
            if (settings.IsTestDatabase)
            {
                await output.WriteLineAsync($"Demo accounts skipped: {settings.Database} is a test database and tSQLt owns its data.");
            }
            else
            {
                await SeedDemoDataAsync(database, passwords, output, cancellationToken);
            }
        }

        await output.WriteLineAsync(pending.Count == 0
            ? $"{settings.Database} is up to date."
            : $"{settings.Database}: {pending.Count} script(s) applied.");
        return Ok;
    }

    private static async Task<int> VerifyAsync(
        MigratorSettings settings, string root, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        var scripts = ScriptFile.Discover(root);
        await using var database = await SqlServer.ConnectAsync(settings, settings.Database, output, cancellationToken);
        await ProjectDatabase.EnforceCollationAsync(database, settings.Database, output, cancellationToken);
        await MigrationHistory.EnsureTablesAsync(database, cancellationToken);

        var applied = await MigrationHistory.AppliedAsync(database, cancellationToken);
        var options = await ProjectDatabase.PendingOptionsAsync(database, settings.Database, cancellationToken);
        string[] problems =
        [
            .. MigrationPlan.Problems(scripts, applied),
            .. options.Select(option => $"{settings.Database} does not have {option} on; run npm run db:migrate to apply it."),
        ];
        if (problems.Length == 0)
        {
            await output.WriteLineAsync($"{settings.Database} matches the scripts in the repository.");
            return Ok;
        }

        foreach (var problem in problems)
        {
            await error.WriteLineAsync(problem);
        }

        return ProblemsFound;
    }

    // Crea los datos de demostración sin migrar; exige SEED_DEMO_DATA=true para no sembrar por accidente
    private static async Task<int> SeedAsync(MigratorSettings settings, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        if (settings.Seed is not { } passwords)
        {
            await error.WriteLineAsync("Set SEED_DEMO_DATA=true to create the demo accounts.");
            return ProblemsFound;
        }

        if (settings.IsTestDatabase)
        {
            await error.WriteLineAsync($"{settings.Database} is a test database: tSQLt owns its data, so no demo account is created.");
            return ProblemsFound;
        }

        await using var database = await SqlServer.ConnectAsync(settings, settings.Database, output, cancellationToken);
        await ProjectDatabase.EnforceCollationAsync(database, settings.Database, output, cancellationToken);
        await MigrationHistory.AcquireLockAsync(database, cancellationToken);
        await SeedDemoDataAsync(database, passwords, output, cancellationToken);
        return Ok;
    }

    private static async Task SeedDemoDataAsync(SqlConnection database, SeedPasswords passwords, TextWriter output, CancellationToken cancellationToken)
    {
        var accounts = await DemoAccounts.SeedAsync(database, passwords, cancellationToken);
        await output.WriteLineAsync(accounts.Count == 0 ? "Demo accounts are up to date." : $"Demo accounts created: {string.Join(", ", accounts)}.");

        // El catálogo se firma con la cuenta del administrador, por eso va después de las cuentas
        var added = await new DemoCatalogue(database, DateTime.UtcNow, cancellationToken).SeedAsync();
        await output.WriteLineAsync(added.IsEmpty
            ? "Demo catalogue is up to date."
            : $"Demo catalogue created: {added.Categories} categories, {added.Products} products, {added.Variants} variants ({added.Units} units), "
              + $"{added.Coupons} coupons, {added.BankAccounts} bank accounts, {added.Branches} branches.");
    }
}
