// cspell:ignore FEFFSELECT
using ShopCart.Migrator.Scripts;
using Shouldly;

namespace ShopCart.Migrator.Tests;

public sealed class ScriptTests
{
    [Theory]
    [InlineData("SELECT 1;\r\nSELECT 2;\r\n")]
    [InlineData("SELECT 1;\rSELECT 2;\r")]
    [InlineData("\uFEFFSELECT 1;\nSELECT 2;\n")]
    public void The_checksum_ignores_line_endings_and_the_byte_order_mark(string text) =>
        ScriptFile.ChecksumOf(text).ShouldBe(ScriptFile.ChecksumOf("SELECT 1;\nSELECT 2;\n"));

    // La regla con la que están anotadas las bases existentes: SHA-256 en hexadecimal minúsculo
    [Fact]
    public void The_checksum_is_the_one_already_recorded_in_existing_databases() =>
        ScriptFile.ChecksumOf("SELECT 1;\n").ShouldBe("b4e0497804e46e0a0b0b8c31975b062152d551bac49c3c2e80932567b4085dcd");

    [Fact]
    public void Splits_on_go_lines_only_and_drops_empty_batches() =>
        SqlBatches.Split("SELECT 'GOAL';\r\n go \r\n\r\nGO\r\nSELECT 2; -- GO\r\nGo")
            .ShouldBe(["SELECT 'GOAL';", "SELECT 2; -- GO"]);

    [Fact]
    public void Migrations_come_before_seeds_each_by_number()
    {
        using var folder = new ScriptsFolder()
            .Write("seed", "S0001__roles.sql", "SELECT 3;")
            .Write("migrations", "V0010__second.sql", "SELECT 2;")
            .Write("migrations", "V0002__first.sql", "SELECT 1;\r\n");

        var scripts = ScriptFile.Discover(folder.Root);

        scripts.Select(script => script.FileName).ShouldBe(["V0002__first.sql", "V0010__second.sql", "S0001__roles.sql"]);
        scripts[0].Number.ShouldBe(2);
        scripts[0].Description.ShouldBe("first");
        scripts[0].Content.ShouldBe("SELECT 1;\n");
    }

    [Theory]
    [InlineData("V1__short.sql")]
    [InlineData("S0001__a_seed_among_migrations.sql")]
    [InlineData("V0001_one_underscore.sql")]
    public void Refuses_a_file_that_does_not_follow_the_pattern(string fileName)
    {
        using var folder = new ScriptsFolder().Write("migrations", fileName, "SELECT 1;");

        Should.Throw<MigrationException>(() => ScriptFile.Discover(folder.Root)).Code.ShouldBe("INVALID_SCRIPT_NAME");
    }

    [Fact]
    public void Refuses_a_number_used_twice()
    {
        using var folder = new ScriptsFolder()
            .Write("migrations", "V0001__one.sql", "SELECT 1;")
            .Write("migrations", "V0001__other.sql", "SELECT 2;");

        Should.Throw<MigrationException>(() => ScriptFile.Discover(folder.Root)).Code.ShouldBe("DUPLICATE_SCRIPT_NUMBER");
    }

    [Fact]
    public void Reads_the_scripts_of_the_repository() =>
        ScriptFile.Discover(Repository.File("db")).Count.ShouldBeGreaterThan(80);
}
