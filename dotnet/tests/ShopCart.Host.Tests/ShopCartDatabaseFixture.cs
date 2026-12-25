using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace ShopCart.Host.Tests;

/// <summary>
/// SQL Server 2022 real con el esquema de producción: los scripts V, R y S del repositorio, en el orden del ejecutor Node
/// (V, luego R, luego S, por número). Así las pruebas leen las mismas tablas que verá EF Core y pueden ejecutar los
/// procedimientos que todavía existen como oráculo de paridad.
/// </summary>
public sealed class ShopCartDatabaseFixture : IAsyncLifetime
{
    // Collation del proyecto (ADR-0025): el orden por nombre depende de ella
    private const string Collation = "Latin1_General_100_CI_AS_SC";
    private const string DatabaseName = "ShopCart";

    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public string ConnectionString => new SqlConnectionStringBuilder(_container.GetConnectionString())
    {
        InitialCatalog = DatabaseName,
    }.ConnectionString;

    private SharedHosts? _hosts;

    /// <summary>Un cliente del Host compartido que apunta a esta base.</summary>
    internal HttpClient CreateClient(string? staffSecondFactor = null, FixedClock? clock = null) =>
        LazyInitializer.EnsureInitialized(ref _hosts, () => new SharedHosts(ConnectionString)).CreateClient(staffSecondFactor, clock);

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using (var master = new SqlConnection(_container.GetConnectionString()))
        {
            await master.OpenAsync();
            await ExecuteAsync(master, $"CREATE DATABASE [{DatabaseName}] COLLATE {Collation}");
        }

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, DatabaseScripts.ControlTables());
        foreach (var script in DatabaseScripts.InExecutionOrder().Concat(DatabaseScripts.ReferenceProcedures()))
        {
            foreach (var batch in DatabaseScripts.Batches(await File.ReadAllTextAsync(script)))
            {
                await ExecuteAsync(connection, batch);
            }
        }

        await ProvisionApplicationAccountAsync(connection);
        await CreateTestTokenAccountsAsync(connection);
    }

    // Los tokens de prueba nombran estas cuentas (TestTokens): el personal y las escrituras exigen que la cuenta exista y esté activa
    private static async Task CreateTestTokenAccountsAsync(SqlConnection connection) =>
        await ExecuteAsync(connection, """
            SET IDENTITY_INSERT dbo.Users ON;
            INSERT INTO dbo.Users (IDUser, IDRole, Email, PasswordHash, FullName)
            VALUES (7, 3, N'cuenta7@tokens.test', N'!', N'Token test account'), (8, 3, N'cuenta8@tokens.test', N'!', N'Token test account');
            SET IDENTITY_INSERT dbo.Users OFF;
            """);

    /// <summary>
    /// Lo que hace <c>provisionAppLogin</c> del ejecutor Node al final de cada arranque (db/runner/src/database.ts): la cuenta de la
    /// aplicación ejecuta procedimientos y lee y escribe tablas solo por los roles shopcart_reader y shopcart_writer. Se repite aquí porque el ejecutor es de Node;
    /// la pila completa (e2e) comprueba el original.
    /// </summary>
    private static async Task ProvisionApplicationAccountAsync(SqlConnection connection) =>
        await ExecuteAsync(connection, """
            CREATE USER shopcart_app WITHOUT LOGIN;
            GRANT EXECUTE ON SCHEMA::dbo TO shopcart_app;
            ALTER ROLE shopcart_reader ADD MEMBER shopcart_app;
            ALTER ROLE shopcart_writer ADD MEMBER shopcart_app;
            REVOKE SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo FROM shopcart_app;
            """);

    public async ValueTask DisposeAsync()
    {
        if (_hosts is not null)
        {
            await _hosts.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, sql);
    }

    public async Task<IReadOnlyList<Dictionary<string, object?>>> QueryAsync(string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync())
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                row[reader.GetName(index)] = await reader.IsDBNullAsync(index) ? null : reader.GetValue(index);
            }

            rows.Add(row);
        }

        return rows;
    }

    /// <summary>Ejecuta la sentencia como la cuenta de la aplicación. Devuelve null si se ejecuta y el mensaje de SQL Server si la rechaza.</summary>
    public async Task<string?> AsApplicationAsync(string statement)
    {
        try
        {
            await ExecuteAsync($"EXECUTE AS USER = 'shopcart_app'; {statement}; REVERT;");
            return null;
        }
        catch (SqlException exception)
        {
            return exception.Message;
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
