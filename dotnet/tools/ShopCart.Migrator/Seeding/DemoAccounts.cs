// cspell:ignore Administrador Operador Cliente
using System.Data;
using Microsoft.Data.SqlClient;
using ShopCart.Identity.Infrastructure;
using ShopCart.Migrator.Database;

namespace ShopCart.Migrator.Seeding;

/// <summary>Rol 1 cliente, 2 operador, 3 administrador (S0001).</summary>
internal sealed record DemoAccount(string Email, string FullName, byte IdRole, Func<SeedPasswords, string> Password);

/// <summary>
/// Las cuentas de demostración (docs/operations/test-accounts.md). Ninguna semilla SQL contiene una contraseña ni un hash: llegan por el
/// entorno, se transforman aquí y solo el hash entra en la base.
/// </summary>
internal static class DemoAccounts
{
    public const string AdminEmail = "admin@shopcart.test";

    // El dominio .test está reservado por la RFC 2606: estas direcciones nunca llegan a un buzón real
    public static readonly DemoAccount[] All =
    [
        new(AdminEmail, "Administrador", 3, passwords => passwords.Admin),
        new("operator@shopcart.test", "Operador", 2, passwords => passwords.Operator),
        new("customer1@shopcart.test", "Cliente Uno", 1, passwords => passwords.Customer),
        new("customer2@shopcart.test", "Cliente Dos", 1, passwords => passwords.Customer),
    ];

    /// <summary>
    /// Crea las que falten y devuelve sus correos. Una cuenta que ya existe no se toca: rotar las contraseñas exige un volumen nuevo. Se
    /// comprueba antes de calcular el hash, que es lo caro.
    /// </summary>
    public static async Task<IReadOnlyList<string>> SeedAsync(SqlConnection connection, SeedPasswords passwords, CancellationToken cancellationToken)
    {
        var created = new List<string>();
        foreach (var account in All)
        {
            await using var find = SqlServer.Command(connection, "SELECT COUNT(*) FROM dbo.Users WHERE Email = @email;")
                .With("@email", SqlDbType.NVarChar, account.Email, 256);
            if (await find.ExecuteScalarAsync(cancellationToken) is not 0)
            {
                continue;
            }

            // Las cuentas con rol solo nacen aquí: el registro público crea únicamente clientes
            await using var insert = SqlServer.Command(connection, "INSERT INTO dbo.Users (IDRole, Email, PasswordHash, FullName) VALUES (@idRole, @email, @passwordHash, @fullName);")
                .With("@idRole", SqlDbType.TinyInt, account.IdRole)
                .With("@email", SqlDbType.NVarChar, account.Email, 256)
                .With("@passwordHash", SqlDbType.NVarChar, await Argon2idPasswordHasher.HashAsync(account.Password(passwords)), 255)
                .With("@fullName", SqlDbType.NVarChar, account.FullName, 120);
            await insert.ExecuteNonQueryAsync(cancellationToken);
            created.Add(account.Email);
        }

        return created;
    }
}
