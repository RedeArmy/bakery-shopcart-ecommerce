using System.Data;
using Microsoft.Data.SqlClient;

namespace ShopCart.Migrator.Database;

/// <summary>Conexiones y sentencias. El texto de las sentencias es constante o viene de los scripts; los valores van como parámetros.</summary>
internal static class SqlServer
{
    // 60 intentos de 2 segundos: cubren con margen el primer arranque del contenedor
    private const int ConnectAttempts = 60;
    private const int CommandTimeoutSeconds = 300;
    private const int AzureSqlDatabaseEdition = 5;
    private static readonly TimeSpan ConnectDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SettleConfirmation = TimeSpan.FromMilliseconds(1500);

    // Falta de permisos para leer el registro: no es un servidor recién creado por el repositorio y no hay nada que esperar
    private static readonly HashSet<int> PermissionDenied = [229, 230, 262, 297, 300, 15003];

    public static string ConnectionString(MigratorSettings settings, string database) => new SqlConnectionStringBuilder
    {
        // compose publica SQL Server solo en IPv4 y en Windows SqlClient agota el tiempo en ::1 antes de probar 127.0.0.1
        DataSource = $"{(settings.Host == "localhost" ? "127.0.0.1" : settings.Host)},{settings.Port}",
        UserID = settings.User,
        Password = settings.Password,
        InitialCatalog = database,
        Encrypt = true,
        TrustServerCertificate = settings.TrustServerCertificate,
        // El bloqueo de aplicación y las transacciones viven en la sesión: una conexión cerrada debe cerrarse de verdad
        Pooling = false,
    }.ConnectionString;

    /// <summary>SQL Server tarda en aceptar conexiones tras arrancar el contenedor: se reintenta en lugar de fallar.</summary>
    public static async Task<SqlConnection> ConnectAsync(MigratorSettings settings, string database, TextWriter output, CancellationToken cancellationToken)
    {
        var attempt = 1;
        while (true)
        {
            var connection = new SqlConnection(ConnectionString(settings, database));
            try
            {
                await connection.OpenAsync(cancellationToken);
                await ConfirmSettledAsync(connection, cancellationToken);
                return connection;
            }
            catch (Exception failure) when (failure is SqlException or InvalidOperationException && attempt < ConnectAttempts)
            {
                await connection.DisposeAsync();
                await output.WriteLineAsync($"Waiting for SQL Server (attempt {attempt}/{ConnectAttempts})...");
                await Task.Delay(ConnectDelay, cancellationToken);
                attempt++;
            }
        }
    }

    /// <summary>
    /// Azure SQL Database (edición 5) es una base suelta, no un servidor: no la crea la herramienta, no tiene registro de errores que
    /// leer y la cuenta de la aplicación vive dentro de la base (ADR-0047).
    /// </summary>
    public static async Task<bool> IsAzureSqlDatabaseAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, "SELECT CAST(SERVERPROPERTY('EngineEdition') AS INT);");
        return await command.ExecuteScalarAsync(cancellationToken) is AzureSqlDatabaseEdition;
    }

    public static SqlCommand Command(SqlConnection connection, string sql, SqlTransaction? transaction = null)
    {
#pragma warning disable CA2100 // sentencias constantes o de los scripts del repositorio; los valores van como parámetros
        return new SqlCommand(sql, connection, transaction) { CommandTimeout = CommandTimeoutSeconds };
#pragma warning restore CA2100
    }

    public static SqlCommand With(this SqlCommand command, string name, SqlDbType type, object? value, int size = 0)
    {
        var parameter = command.Parameters.Add(name, type);
        if (size != 0)
        {
            parameter.Size = size;
        }

        parameter.Value = value ?? DBNull.Value;
        return command;
    }

    public static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // Se da por asentado solo si dos lecturas separadas coinciden: una sola puede caer antes de que el registro anuncie el cambio
    private static async Task ConfirmSettledAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        // En Azure no hay primer arranque que esperar, y la sola mención de master.dbo.xp_readerrorlog ya falla
        if (await IsAzureSqlDatabaseAsync(connection, cancellationToken)
            || await ReadStartupAsync(connection, cancellationToken) is not { } first)
        {
            return;
        }

        ThrowIfInitialising(first);
        await Task.Delay(SettleConfirmation, cancellationToken);
        if (await ReadStartupAsync(connection, cancellationToken) is { } second)
        {
            ThrowIfInitialising(second);
        }
    }

    private static void ThrowIfInitialising(ServerStartup startup)
    {
        if (startup.IsInitialising)
        {
            throw new InvalidOperationException("The server is still finishing its first start.");
        }
    }

    // La tabla es una variable de tabla para no crear objetos en tempdb mientras el servidor lo está reconstruyendo
    private static async Task<ServerStartup?> ReadStartupAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = Command(connection, """
                DECLARE @ErrorLog TABLE (LogDate DATETIME, ProcessInfo NVARCHAR(50), LogText NVARCHAR(MAX));
                INSERT INTO @ErrorLog EXEC master.dbo.xp_readerrorlog 0, 1, N'default collation';
                SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM @ErrorLog WHERE LogText LIKE N'Attempting to change default collation%') THEN 1 ELSE 0 END AS BIT),
                       CAST(CASE WHEN EXISTS (SELECT 1 FROM @ErrorLog WHERE LogText LIKE N'The default collation was successfully changed%') THEN 1 ELSE 0 END AS BIT),
                       CAST(SERVERPROPERTY('Collation') AS NVARCHAR(128)),
                       DATEDIFF(SECOND, (SELECT sqlserver_start_time FROM sys.dm_os_sys_info), SYSDATETIME());
                """);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken)
                ? new ServerStartup(reader.GetBoolean(0), reader.GetBoolean(1), reader.GetString(2), reader.GetInt32(3))
                : null;
        }
        catch (SqlException denied) when (PermissionDenied.Contains(denied.Number))
        {
            return null;
        }
    }
}
