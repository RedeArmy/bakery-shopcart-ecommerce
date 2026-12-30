using System.Data;
using System.Diagnostics;
using Microsoft.Data.SqlClient;
using ShopCart.Migrator.Scripts;

namespace ShopCart.Migrator.Database;

/// <summary>El historial de la base: qué se aplicó, con qué suma, y el bloqueo que impide dos migraciones a la vez.</summary>
public static class MigrationHistory
{
    /// <summary>
    /// Las crea la herramienta porque debe anotar la V0001 antes de que exista ninguna tabla. <c>ObjectVersions</c> es el historial de
    /// los objetos programables que hubo: las migraciones que los retiraron la actualizan y el backend la lee.
    /// </summary>
    public const string ControlTables = """
        IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
        BEGIN
          CREATE TABLE dbo.SchemaVersion (
            IDSchemaVersion INT IDENTITY(1,1) CONSTRAINT PK_SchemaVersion PRIMARY KEY,
            Number          INT NOT NULL,
            Type            CHAR(1) NOT NULL CONSTRAINT CK_SchemaVersion_Type CHECK (Type IN ('V','R','S')),
            Description     NVARCHAR(200) NOT NULL,
            FileName        NVARCHAR(260) NOT NULL,
            Checksum        CHAR(64) NOT NULL,
            ExecutedBy      NVARCHAR(128) NOT NULL CONSTRAINT DF_SchemaVersion_ExecutedBy DEFAULT SUSER_SNAME(),
            ExecutedAt      DATETIME2(3) NOT NULL CONSTRAINT DF_SchemaVersion_ExecutedAt DEFAULT SYSUTCDATETIME(),
            DurationMs      INT NOT NULL,
            IsSuccessful    BIT NOT NULL
          );
          CREATE INDEX IX_SchemaVersion_TypeNumber ON dbo.SchemaVersion (Type, Number) INCLUDE (Checksum, IsSuccessful);
        END;

        IF OBJECT_ID(N'dbo.ObjectVersions', N'U') IS NULL
        BEGIN
          CREATE TABLE dbo.ObjectVersions (
            IDObjectVersion    INT IDENTITY(1,1) CONSTRAINT PK_ObjectVersions PRIMARY KEY,
            ObjectName         SYSNAME NOT NULL,
            ObjectType         CHAR(2) NOT NULL CONSTRAINT CK_ObjectVersions_ObjectType CHECK (ObjectType IN ('P','V','IF','TR')),
            Version            NVARCHAR(20) NOT NULL,
            Checksum           CHAR(64) NOT NULL,
            DefinitionChecksum CHAR(64) NOT NULL,
            IDSchemaVersion    INT NOT NULL CONSTRAINT FK_ObjectVersions_SchemaVersion REFERENCES dbo.SchemaVersion (IDSchemaVersion),
            Change             NVARCHAR(300) NOT NULL,
            IsCurrent          BIT NOT NULL,
            CONSTRAINT UQ_ObjectVersions UNIQUE (ObjectName, Version)
          );
        END;
        """;

    private const int LockTimeoutMilliseconds = 60_000;

    public static async Task AcquireLockAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(connection, """
            EXEC @result = sys.sp_getapplock
              @Resource = N'ShopCart.Migrations', @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = @timeout;
            """).With("@timeout", SqlDbType.Int, LockTimeoutMilliseconds);
        var result = command.Parameters.Add("@result", SqlDbType.Int);
        result.Direction = ParameterDirection.Output;
        await command.ExecuteNonQueryAsync(cancellationToken);
        if ((int)result.Value < 0)
        {
            throw new MigrationException("LOCK_NOT_ACQUIRED", "Another migration run holds the lock");
        }
    }

    public static Task EnsureTablesAsync(SqlConnection connection, CancellationToken cancellationToken) =>
        SqlServer.ExecuteAsync(connection, ControlTables, cancellationToken);

    /// <summary>La última ejecución correcta de cada migración y semilla; los intentos fallidos quedan como historial.</summary>
    public static async Task<IReadOnlyList<AppliedScript>> AppliedAsync(SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(connection, """
            SELECT sv.Type, sv.Number, sv.FileName, sv.Checksum
            FROM dbo.SchemaVersion AS sv
            WHERE sv.IsSuccessful = 1 AND sv.Type IN ('V', 'S')
              AND sv.IDSchemaVersion = (
                SELECT MAX(x.IDSchemaVersion) FROM dbo.SchemaVersion AS x
                WHERE x.Type = sv.Type AND x.Number = sv.Number AND x.IsSuccessful = 1);
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var applied = new List<AppliedScript>();
        while (await reader.ReadAsync(cancellationToken))
        {
            applied.Add(new AppliedScript(Enum.Parse<ScriptType>(reader.GetString(0)), reader.GetInt32(1), reader.GetString(2), reader.GetString(3)));
        }

        return applied;
    }

    /// <summary>Cada script va en su transacción; si falla, se deshace entero y el intento queda anotado.</summary>
    public static async Task ApplyAsync(SqlConnection connection, ScriptFile script, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            foreach (var batch in SqlBatches.Split(script.Content))
            {
                await using var command = SqlServer.Command(connection, batch, transaction);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await RecordAsync(connection, transaction, script, watch.ElapsedMilliseconds, true, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            // Con XACT_ABORT la transacción puede estar ya cerrada: ni el rollback ni la anotación deben ocultar la causa
            try
            {
                await transaction.RollbackAsync(cancellationToken);
                await RecordAsync(connection, null, script, watch.ElapsedMilliseconds, false, cancellationToken);
            }
            catch (Exception secondary) when (secondary is SqlException or InvalidOperationException)
            {
                // La causa original es la que se informa
            }

            throw;
        }
        finally
        {
            await transaction.DisposeAsync();
        }
    }

    private static async Task RecordAsync(
        SqlConnection connection, SqlTransaction? transaction, ScriptFile script, long milliseconds, bool successful, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(connection, """
            INSERT INTO dbo.SchemaVersion (Number, Type, Description, FileName, Checksum, DurationMs, IsSuccessful)
            VALUES (@number, @type, @description, @fileName, @checksum, @duration, @successful);
            """, transaction)
            .With("@number", SqlDbType.Int, script.Number)
            .With("@type", SqlDbType.Char, script.Type.ToString(), 1)
            .With("@description", SqlDbType.NVarChar, script.Description, 200)
            .With("@fileName", SqlDbType.NVarChar, script.FileName, 260)
            .With("@checksum", SqlDbType.Char, script.Checksum, 64)
            .With("@duration", SqlDbType.Int, (int)milliseconds)
            .With("@successful", SqlDbType.Bit, successful);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
