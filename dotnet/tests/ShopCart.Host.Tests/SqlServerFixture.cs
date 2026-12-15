using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace ShopCart.Host.Tests;

/// <summary>
/// SQL Server 2022 real en un contenedor, compartido por las pruebas que lo necesitan. Es el arnés sobre el que
/// los contextos probarán sus repositorios. El collation del proyecto se aplica al crear la base de datos con las
/// migraciones, no al servidor.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public async Task<T?> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        return (T?)await command.ExecuteScalarAsync(cancellationToken);
    }
}
