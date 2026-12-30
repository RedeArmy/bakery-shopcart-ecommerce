// cspell:ignore tooshort
using ShopCart.Migrator.Database;
using Shouldly;

namespace ShopCart.Migrator.Tests;

public sealed class SettingsTests
{
    private static Dictionary<string, string> Env(params (string Name, string Value)[] variables)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["MSSQL_SA_PASSWORD"] = "sa-password" };
        foreach (var (name, value) in variables)
        {
            env[name] = value;
        }

        return env;
    }

    [Fact]
    public void Applies_the_defaults()
    {
        var settings = MigratorSettings.From(Env());

        (settings.Host, settings.Port, settings.User, settings.Database).ShouldBe(("localhost", 1433, "sa", "ShopCart"));
        settings.TrustServerCertificate.ShouldBeTrue();
        settings.AppLogin.ShouldBeNull();
        settings.Seed.ShouldBeNull();
        settings.IsTestDatabase.ShouldBeFalse();
    }

    [Fact]
    public void The_migration_variables_win_over_the_ones_of_the_application()
    {
        var settings = MigratorSettings.From(Env(
            ("MIGRATION_PASSWORD", "other"), ("DB_HOST", "db"), ("MIGRATION_HOST", "host"), ("DB_PORT", "1"), ("MIGRATION_PORT", "2"),
            ("DB_TRUST_SERVER_CERTIFICATE", "false"), ("DB_NAME", "ShopCart_CI")));

        (settings.Password, settings.Host, settings.Port).ShouldBe(("other", "host", 2));
        settings.TrustServerCertificate.ShouldBeFalse();
        settings.IsTestDatabase.ShouldBeTrue();
    }

    [Theory]
    [InlineData("MSSQL_SA_PASSWORD", "")]
    [InlineData("DB_NAME", "ShopCart; DROP")]
    [InlineData("DB_PORT", "0")]
    [InlineData("DB_PORT", "65536")]
    [InlineData("SEED_DEMO_DATA", "yes")]
    public void Refuses_a_value_that_is_not_valid(string variable, string value) =>
        Should.Throw<ConfigurationException>(() => MigratorSettings.From(Env((variable, value))));

    [Theory]
    [InlineData("bad name", "long-enough")]
    [InlineData("shopcart_app", "short")]
    public void Refuses_an_invalid_application_login(string user, string password) =>
        Should.Throw<ConfigurationException>(() => MigratorSettings.From(Env(("DB_APP_USER", user), ("DB_APP_PASSWORD", password))));

    [Fact]
    public void Reads_the_application_login_with_its_default_name() =>
        MigratorSettings.From(Env(("DB_APP_PASSWORD", "long-enough"))).AppLogin.ShouldBe(new AppLogin("shopcart_app", "long-enough"));

    [Fact]
    public void Reads_the_three_passwords_of_the_demo_accounts() =>
        MigratorSettings.From(Env(
                ("SEED_DEMO_DATA", "true"), ("SEED_ADMIN_PASSWORD", "admin-password"),
                ("SEED_OPERATOR_PASSWORD", "operator-password"), ("SEED_CUSTOMER_PASSWORD", "customer-password")))
            .Seed.ShouldBe(new SeedPasswords("admin-password", "operator-password", "customer-password"));

    [Theory]
    [InlineData("")]
    [InlineData("tooshort")]
    public void Refuses_a_demo_password_the_api_would_not_accept_without_printing_it(string password)
    {
        var refused = Should.Throw<ConfigurationException>(() =>
            MigratorSettings.From(Env(("SEED_DEMO_DATA", "true"), ("SEED_ADMIN_PASSWORD", password))));

        refused.Message.ShouldContain("SEED_ADMIN_PASSWORD");
        refused.Message.ShouldNotContain("tooshort");
    }

    [Fact]
    public void Reads_a_dot_env_file_as_node_does() =>
        DotEnv.Parse("# comment\r\nA=1\r\nexport B = two words # note\nC=\"quoted # not a note\"\nD='x'\nE=\nnot a line\n")
            .ShouldBe([("A", "1"), ("B", "two words"), ("C", "quoted # not a note"), ("D", "x"), ("E", "")]);

    // El collation está repetido en los archivos que arrancan SQL Server: si divergen, tempdb tendría otro
    [Theory]
    [InlineData("docker-compose.yml")]
    [InlineData("docker-compose.sql-test.yml")]
    [InlineData(".github/workflows/ci.yml")]
    public void Every_server_of_the_repository_starts_with_the_project_collation(string file) =>
        File.ReadAllText(Repository.File(file.Split('/'))).ShouldContain($"MSSQL_COLLATION: {ProjectDatabase.Collation}");

    [Theory]
    [InlineData(true, false, ProjectDatabase.Collation, 600, true)]
    [InlineData(true, true, ProjectDatabase.Collation, 1, false)]
    [InlineData(false, false, "SQL_Latin1_General_CP1_CI_AS", 30, true)]
    [InlineData(false, false, "SQL_Latin1_General_CP1_CI_AS", 120, false)]
    public void Waits_while_the_server_finishes_its_first_start(bool started, bool finished, string collation, int uptime, bool initialising) =>
        new ServerStartup(started, finished, collation, uptime).IsInitialising.ShouldBe(initialising);
}
