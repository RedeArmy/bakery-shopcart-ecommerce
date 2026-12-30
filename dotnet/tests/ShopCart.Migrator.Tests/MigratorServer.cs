using Microsoft.Data.SqlClient;
using ShopCart.Migrator.Database;
using ShopCart.Migrator.Tests;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(MigratorServer))]

namespace ShopCart.Migrator.Tests;

/// <summary>Un SQL Server real para recorrer los comandos de principio a fin. Cada prueba usa una base con nombre propio.</summary>
public sealed class MigratorServer : IAsyncLifetime
{
    // Con el collation del proyecto desde el arranque, como en compose
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .WithEnvironment("MSSQL_COLLATION", ProjectDatabase.Collation)
        .Build();

    private int _databases;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        // El contenedor acepta conexiones antes de aplicar MSSQL_COLLATION: crear una base en esa ventana apaga el servidor (error 3434).
        // Se espera con la misma comprobación de la herramienta, antes de que ninguna prueba cree la suya
        try
        {
            await using var settled = await SqlServer.ConnectAsync(
                MigratorSettings.From(VariablesFor("master")), "master", TextWriter.Null, TestContext.Current.CancellationToken);
        }
        catch (SqlException failure)
        {
            // En el CI el servidor ha dejado de responder tras darse por listo, sin que se sepa por qué: el fallo lleva el final de su registro
            var (stdout, stderr) = await _container.GetLogsAsync(ct: TestContext.Current.CancellationToken);
            throw new InvalidOperationException(
                $"SQL Server stopped answering (container {_container.State}).{Environment.NewLine}{Tail(stdout + stderr)}",
                failure);
        }
    }

    private static string Tail(string log) => string.Join('\n', log.Split('\n').TakeLast(60));

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public string NewDatabaseName() => $"Migrator_{Interlocked.Increment(ref _databases)}";

    /// <summary>Las variables con las que correría la herramienta contra una base de este servidor.</summary>
    public Dictionary<string, string> VariablesFor(string database)
    {
        var connection = new SqlConnectionStringBuilder(_container.GetConnectionString());
        var server = connection.DataSource.Split(',');
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MIGRATION_HOST"] = server[0],
            ["MIGRATION_PORT"] = server[1],
            ["MIGRATION_PASSWORD"] = connection.Password,
            ["DB_NAME"] = database,
        };
    }

    public string ConnectionString(string database, string? user = null, string? password = null)
    {
        var connection = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = database, Pooling = false };
        if (user is not null)
        {
            (connection.UserID, connection.Password) = (user, password);
        }

        return connection.ConnectionString;
    }
}
