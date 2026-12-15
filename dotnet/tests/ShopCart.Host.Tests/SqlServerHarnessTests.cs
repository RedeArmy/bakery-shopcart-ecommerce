using Shouldly;

namespace ShopCart.Host.Tests;

[Trait("Category", "Database")]
public sealed class SqlServerHarnessTests(SqlServerFixture database) : IClassFixture<SqlServerFixture>
{
    [Fact]
    public async Task Starts_a_real_sql_server_2022()
    {
        var version = await database.ScalarAsync<string>(
            "SELECT CONVERT(NVARCHAR(128), SERVERPROPERTY('ProductMajorVersion'))", TestContext.Current.CancellationToken);

        version.ShouldBe("16");
    }
}
