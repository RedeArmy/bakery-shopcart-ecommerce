using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>
/// Lo que la cuenta de la aplicación puede leer de las cuentas de usuario y de la bitácora (V0022). Lo importante es lo que no puede:
/// el hash de la contraseña. Se prueba como la cuenta de la aplicación, no como el administrador de la base.
/// </summary>
[Trait("Category", "Database")]
[Collection(SharedDatabase.Name)]
public sealed class UsersReadPermissionTests(ShopCartDatabaseFixture database)
{
    [Theory]
    [InlineData("SELECT IDUser, IDRole, Email, FullName, Phone, IsActive, LockedUntil, CreatedAt, IsGuest FROM dbo.Users")]
    [InlineData("SELECT COUNT(*) FROM dbo.Users WHERE IsGuest = 0 AND IsActive = 1")]
    [InlineData("SELECT IDRole, Name FROM dbo.Roles")]
    [InlineData("SELECT IDAuditLog, Module, EntityName, EntityKey, Action, PreviousValue, NewValue, IDUser, CreatedAt FROM dbo.AuditLog")]
    public async Task Reads_what_the_account_list_and_the_audit_log_show(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldBeNull();

    [Theory]
    [InlineData("SELECT PasswordHash FROM dbo.Users")]
    [InlineData("SELECT FailedAttempts FROM dbo.Users")]
    [InlineData("SELECT EmailKey FROM dbo.Users")]
    [InlineData("SELECT * FROM dbo.Users")]
    [InlineData("SELECT Email FROM dbo.Users WHERE PasswordHash = N'x'")]
    public async Task Cannot_read_the_password_hash_nor_the_columns_of_the_lock(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");

    [Theory]
    [InlineData("UPDATE dbo.Users SET IsActive = 0")]
    [InlineData("DELETE FROM dbo.AuditLog")]
    [InlineData("INSERT dbo.Roles (IDRole, Name) VALUES (9, N'Root')")]
    public async Task Cannot_write_any_of_them(string statement) =>
        (await database.AsApplicationAsync(statement)).ShouldNotBeNull().ShouldContain("denied");
}
