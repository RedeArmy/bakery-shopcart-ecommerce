using Microsoft.Data.SqlClient;

namespace ShopCart.Host.Tests;

/// <summary>
/// La base de datos de una clase de pruebas: una copia propia del esquema de producción en el servidor compartido
/// (<see cref="DatabaseServer"/>), para leer las mismas tablas que verá EF Core y ejecutar los procedimientos que todavía existen como
/// oráculo de paridad.
/// </summary>
public sealed class ShopCartDatabaseFixture(DatabaseServer server) : IAsyncLifetime
{
    private SharedHosts? _hosts;

    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>Donde guardan los comprobantes los Host que apuntan a esta base.</summary>
    public string ProofsDirectory => DatabaseApiFactory.ProofsDirectoryFor(ConnectionString);

    /// <summary>Un cliente del Host compartido que apunta a esta base.</summary>
    internal HttpClient CreateClient(string? staffSecondFactor = null, FixedClock? clock = null) =>
        LazyInitializer.EnsureInitialized(ref _hosts, () => new SharedHosts(ConnectionString)).CreateClient(staffSecondFactor, clock);

    public async ValueTask InitializeAsync() => ConnectionString = await server.CreateDatabaseAsync();

    public async ValueTask DisposeAsync()
    {
        if (_hosts is not null)
        {
            await _hosts.DisposeAsync();
        }

        if (Directory.Exists(ProofsDirectory))
        {
            Directory.Delete(ProofsDirectory, recursive: true);
        }

        await server.DropDatabaseAsync(ConnectionString);
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await DatabaseServer.ExecuteAsync(connection, sql);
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
            // Un disparador que lanza corta el lote: sin el CATCH la conexión volvería al grupo suplantando a la aplicación
            await ExecuteAsync($"EXECUTE AS USER = 'shopcart_app'; BEGIN TRY {statement}; END TRY BEGIN CATCH REVERT; THROW; END CATCH; REVERT;");
            return null;
        }
        catch (SqlException exception)
        {
            return exception.Message;
        }
    }
}
