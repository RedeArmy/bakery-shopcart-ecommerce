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

    // Nada de esto puede crear objetos en tempdb, ni siquiera una variable de tabla: el cambio de collation reconstruye sus tablas de
    // sistema y, si otra sesión las tiene tomadas, se interbloquean, SQL Server elige al cambio como víctima y se apaga (1205 y 3434).
    // Por eso el registro se recorre tal como llega, sin guardarlo antes en una tabla (TD-52)
    private static async Task<ServerStartup?> ReadStartupAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            await using var command = Command(connection, """
                EXEC master.dbo.xp_readerrorlog 0, 1, N'default collation';
                SELECT CAST(SERVERPROPERTY('Collation') AS NVARCHAR(128)),
                       DATEDIFF(SECOND, (SELECT sqlserver_start_time FROM sys.dm_os_sys_info), SYSDATETIME());
                """);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var (started, finished) = (false, false);
            do
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    // Las filas del registro traen fecha, proceso y texto; la última consulta, el collation y los segundos en marcha
                    if (reader.FieldCount == 2)
                    {
                        return new ServerStartup(started, finished, reader.GetString(0), reader.GetInt32(1));
                    }

                    var line = reader.GetString(2);
                    started |= line.StartsWith("Attempting to change default collation", StringComparison.Ordinal);
                    finished |= line.StartsWith("The default collation was successfully changed", StringComparison.Ordinal);
                }
            }
            while (await reader.NextResultAsync(cancellationToken));

            return null;
        }
        catch (SqlException denied) when (PermissionDenied.Contains(denied.Number))
        {
            return null;
        }
    }
}
