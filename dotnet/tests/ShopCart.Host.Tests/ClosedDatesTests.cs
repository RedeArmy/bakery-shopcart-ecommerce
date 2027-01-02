// cspell:disable
using System.Net;
using System.Text.Json.Nodes;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El administrador cierra y vuelve a abrir fechas (TD-46).</summary>
public sealed class ClosedDatesTests(ShopCartDatabaseFixture database) : IClassFixture<ShopCartDatabaseFixture>
{
    private const string Path = "/api/v1/admin/closed-dates";

    [Fact]
    public async Task A_date_is_closed_renamed_and_opened_again_and_the_log_says_so()
    {
        var administrator = await SignInAsync("Administrator", 3);

        var closed = await SendAsync(HttpMethod.Put, "/2099-12-25", administrator, """{"reason":"Navidad"}""");
        await SendAsync(HttpMethod.Put, "/2099-12-25", administrator, """{"reason":"Feriado"}""");
        var listed = await ApiClient.GetAsync(database, Path, administrator);

        closed.Status.ShouldBe(HttpStatusCode.OK);
        OpenApiContract.Load().Check("PUT", $"{Path}/{{date}}", 200, closed.Body).ShouldBeEmpty();
        var only = listed.Body!["dates"]!.AsArray().ShouldHaveSingleItem()!;
        only["date"]!.GetValue<string>().ShouldBe("2099-12-25");
        only["reason"]!.GetValue<string>().ShouldBe("Feriado");
        only["orders"]!.GetValue<int>().ShouldBe(0);

        var reopened = await SendAsync(HttpMethod.Delete, "/2099-12-25", administrator, null);

        reopened.Body!["dates"]!.AsArray().ShouldBeEmpty();
        (await database.QueryAsync("SELECT Action FROM dbo.AuditLog WHERE EntityName = N'ClosedDate'")).Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("/2099-13-01", "{}")]
    [InlineData("/hoy", "{}")]
    public async Task A_date_that_is_not_a_day_is_refused(string date, string body) =>
        (await SendAsync(HttpMethod.Put, date, await SignInAsync("Administrator", 3), body)).Status.ShouldBe(HttpStatusCode.BadRequest);

    [Fact]
    public async Task Only_an_administrator_closes_a_date() =>
        (await SendAsync(HttpMethod.Put, "/2099-01-01", await SignInAsync("Customer", 1), "{}")).Status.ShouldBe(HttpStatusCode.Forbidden);

    private Task<ApiWriteResponse> SendAsync(HttpMethod method, string suffix, string token, string? body) =>
        ApiClient.SendAsync(database, method, Path + suffix, token, body, null);

    private async Task<string> SignInAsync(string role, int roleId)
    {
        var row = (await database.QueryAsync($"""
            INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName)
            VALUES ({roleId}, N'cierres-{Guid.NewGuid():N}@shopcart.test', N'x', N'Persona de prueba');
            SELECT CAST(SCOPE_IDENTITY() AS INT) AS Id;
            """))[0];
        return TestTokens.Sign(role, row["Id"]!.ToString()!);
    }
}
