using ShopCart.Migrator.Scripts;
using Shouldly;

namespace ShopCart.Migrator.Tests;

public sealed class MigrationPlanTests
{
    private static ScriptFile Script(ScriptType type, int number, string checksum = "a") =>
        new(type, number, $"{type}{number:D4}__x.sql", "x", "SELECT 1;", checksum);

    private static AppliedScript Applied(ScriptType type, int number, string checksum = "a") =>
        new(type, number, $"{type}{number:D4}__x.sql", checksum);

    [Fact]
    public void Runs_everything_on_an_empty_database() =>
        MigrationPlan.Pending([Script(ScriptType.V, 1), Script(ScriptType.V, 2), Script(ScriptType.S, 1)], [])
            .Select(script => (script.Type, script.Number))
            .ShouldBe([(ScriptType.V, 1), (ScriptType.V, 2), (ScriptType.S, 1)]);

    [Fact]
    public void Runs_only_the_new_migration() =>
        MigrationPlan.Pending([Script(ScriptType.V, 1), Script(ScriptType.V, 2)], [Applied(ScriptType.V, 1)])
            .ShouldHaveSingleItem().Number.ShouldBe(2);

    [Theory]
    [InlineData("MIGRATION_DRIFT", 1, "changed", 0)]
    [InlineData("MIGRATION_MISSING", 9, "a", 0)]
    [InlineData("MIGRATION_OUT_OF_ORDER", 2, "a", 1)]
    public void Refuses_a_dangerous_change(string code, int applied, string appliedChecksum, int alsoOnDisk)
    {
        ScriptFile[] scripts = alsoOnDisk == 0 ? [Script(ScriptType.V, 1)] : [Script(ScriptType.V, 1), Script(ScriptType.V, 2)];
        AppliedScript[] history = [Applied(ScriptType.V, applied, appliedChecksum)];

        Should.Throw<MigrationException>(() => MigrationPlan.Pending(scripts, history)).Code.ShouldBe(code);
        MigrationPlan.Problems(scripts, history).ShouldHaveSingleItem().ShouldStartWith(code);
    }

    [Fact]
    public void Runs_a_seed_again_only_when_it_changes()
    {
        MigrationPlan.Pending([Script(ScriptType.S, 1)], [Applied(ScriptType.S, 1)]).ShouldBeEmpty();
        MigrationPlan.Pending([Script(ScriptType.S, 1, "b")], [Applied(ScriptType.S, 1)]).ShouldHaveSingleItem();
    }

    [Fact]
    public void Verification_reports_what_is_pending()
    {
        MigrationPlan.Problems([Script(ScriptType.V, 1)], []).ShouldBe(["V0001__x.sql is pending"]);
        MigrationPlan.Problems([Script(ScriptType.V, 1)], [Applied(ScriptType.V, 1)]).ShouldBeEmpty();
    }
}
