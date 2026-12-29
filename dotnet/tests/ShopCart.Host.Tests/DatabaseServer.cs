using Microsoft.Data.SqlClient;
using ShopCart.Host.Tests;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(DatabaseServer))]

namespace ShopCart.Host.Tests;

/// <summary>
/// Un solo SQL Server 2022 para todas las pruebas de base de datos: levantarlo y migrarlo tarda más que las pruebas. El esquema de
/// producción (los scripts V, R y S del repositorio, en el orden del ejecutor Node) se crea una vez en una base modelo, y cada clase
/// recibe una copia suya por respaldo y restauración, así que no comparten filas y pueden correr a la vez.
/// </summary>
public sealed class DatabaseServer : IAsyncDisposable
{
    // Collation del proyecto (ADR-0025): el orden por nombre depende de ella
    private const string Collation = "Latin1_General_100_CI_AS_SC";
    private const string Template = "ShopCart";
    private const string Data = "/var/opt/mssql/data";

    private MsSqlContainer? _container;
    private Task? _ready;
    private readonly Lock _starting = new();
    private int _copies;

    /// <summary>La cadena de conexión de una base nueva, igual que recién migrada.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        // Perezoso: las pruebas que no usan base de datos no levantan el contenedor
        lock (_starting)
        {
            _ready ??= PrepareAsync();
        }

        await _ready;
        var name = $"{Template}_{Interlocked.Increment(ref _copies)}";
        await OnMasterAsync($"""
            RESTORE DATABASE [{name}] FROM DISK = N'{Data}/{Template}.bak'
            WITH MOVE N'{Template}' TO N'{Data}/{name}.mdf', MOVE N'{Template}_log' TO N'{Data}/{name}_log.ldf'
            """);
        return ConnectionStringOf(name);
    }

    public async Task DropDatabaseAsync(string connectionString)
    {
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        await using (var pooled = new SqlConnection(connectionString))
        {
            SqlConnection.ClearPool(pooled);
        }

        await OnMasterAsync($"ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}];");
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
        }
    }

    private async Task PrepareAsync()
    {
        _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _container.StartAsync();
        await OnMasterAsync($"CREATE DATABASE [{Template}] COLLATE {Collation}");

        await using (var connection = new SqlConnection(ConnectionStringOf(Template)))
        {
            await connection.OpenAsync();
            await ExecuteAsync(connection, DatabaseScripts.ControlTables());
            foreach (var script in DatabaseScripts.InExecutionOrder().Concat(DatabaseScripts.ReferenceProcedures()))
            {
                foreach (var batch in DatabaseScripts.Batches(await File.ReadAllTextAsync(script)))
                {
                    await ExecuteAsync(connection, batch);
                }
            }

            await RecordMigrationsAsync(connection);
            await ProvisionApplicationAccountAsync(connection);
            await CreateTestTokenAccountsAsync(connection);
        }

        await OnMasterAsync($"BACKUP DATABASE [{Template}] TO DISK = N'{Data}/{Template}.bak' WITH INIT");
    }

    // Lo que el ejecutor Node anota al aplicar cada migración: /health/ready exige que el esquema esté al día
    private static async Task RecordMigrationsAsync(SqlConnection connection) =>
        await ExecuteAsync(connection, "INSERT INTO dbo.SchemaVersion (Number, Type, Description, FileName, Checksum, DurationMs, IsSuccessful) VALUES "
            + string.Join(", ", DatabaseScripts.MigrationNumbers().Select(number => $"({number}, 'V', N'test', N'test', REPLICATE('0', 64), 0, 1)")));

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

    private string ConnectionStringOf(string database) =>
        new SqlConnectionStringBuilder(_container!.GetConnectionString()) { InitialCatalog = database }.ConnectionString;

    private async Task OnMasterAsync(string sql)
    {
        await using var connection = new SqlConnection(_container!.GetConnectionString());
        await connection.OpenAsync();
        await ExecuteAsync(connection, sql);
    }

    internal static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await command.ExecuteNonQueryAsync();
    }
}
