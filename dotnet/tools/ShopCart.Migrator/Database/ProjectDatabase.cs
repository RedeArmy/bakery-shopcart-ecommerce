using System.Data;
using Microsoft.Data.SqlClient;

namespace ShopCart.Migrator.Database;

/// <summary>La base del proyecto: su collation, las opciones que no pueden ir en una migración y el login de la aplicación.</summary>
internal static class ProjectDatabase
{
    /// <summary>No distingue mayúsculas, sí acentos, y reconoce los caracteres suplementarios (ADR-0025).</summary>
    public const string Collation = "Latin1_General_100_CI_AS_SC";

    // 3434: el cambio de collation por defecto no admite otras bases creándose y el servidor se apaga; 6005: apagado en curso
    private static readonly HashSet<int> ShutdownErrors = [3434, 6005];

    // ALTER DATABASE ... SET no puede ir en la transacción de un script. La espera de READ_COMMITTED_SNAPSHOT deshace las sesiones
    // abiertas, así que cada opción se aplica solo si falta
    private static readonly (string Name, string Check, string Clause)[] Options =
    [
        ("READ_COMMITTED_SNAPSHOT", "is_read_committed_snapshot_on = 1", "SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK AFTER 30 SECONDS"),
        ("QUERY_STORE", "is_query_store_on = 1", "SET QUERY_STORE = ON (OPERATION_MODE = READ_WRITE, QUERY_CAPTURE_MODE = AUTO)"),
        ("PAGE_VERIFY", "page_verify_option_desc = N'CHECKSUM'", "SET PAGE_VERIFY CHECKSUM"),
    ];

    /// <summary>Crea la base si falta y la deja con las opciones del sistema; devuelve las opciones que aplicó.</summary>
    public static async Task<IReadOnlyList<string>> PrepareAsync(SqlConnection master, string name, bool azure, CancellationToken cancellationToken)
    {
        if (azure)
        {
            await RequireAsync(master, name, cancellationToken);
        }
        else
        {
            await CreateIfMissingAsync(master, name, cancellationToken);
        }

        var pending = await PendingOptionsAsync(master, name, cancellationToken);
        foreach (var option in pending)
        {
            var clause = Options.Single(candidate => candidate.Name == option).Clause;
            await using var alter = SqlServer.Command(master, $"""
                DECLARE @statement NVARCHAR(500) = N'ALTER DATABASE ' + QUOTENAME(@name) + N' {clause};';
                EXEC sys.sp_executesql @statement;
                """).With("@name", SqlDbType.NVarChar, name, 128);
            await alter.ExecuteNonQueryAsync(cancellationToken);
        }

        return pending;
    }

    // En Azure la base se crea en el portal: un CREATE DATABASE sin objetivo de servicio la daría de pago
    private static async Task RequireAsync(SqlConnection master, string name, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(master, "SELECT COUNT(*) FROM sys.databases WHERE name = @name;")
            .With("@name", SqlDbType.NVarChar, name, 128);
        if (await command.ExecuteScalarAsync(cancellationToken) is 0)
        {
            throw new MigrationException(
                "DATABASE_MISSING",
                $"{name} does not exist. In Azure SQL Database create it first, in the portal, with the collation {Collation}: the tool does "
                + "not create it because it could not choose the free offer.");
        }
    }

    private static async Task CreateIfMissingAsync(SqlConnection master, string name, CancellationToken cancellationToken)
    {
        try
        {
            // El collation es una constante: CREATE DATABASE no admite parámetros en COLLATE
            await using var create = SqlServer.Command(master, $"""
                DECLARE @create NVARCHAR(500) = N'CREATE DATABASE ' + QUOTENAME(@name) + N' COLLATE {Collation};';
                IF DB_ID(@name) IS NULL EXEC sys.sp_executesql @create;
                """).With("@name", SqlDbType.NVarChar, name, 128);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException shutdown) when (ShutdownErrors.Contains(shutdown.Number))
        {
            throw new MigrationException(
                "SERVER_SHUT_DOWN",
                $"SQL Server shut down while {name} was being created, which happens when the database is created before the server "
                + "finishes its first start. Recreate the server (locally: docker compose down --volumes) and run the migrations again.");
        }
    }

    public static async Task<IReadOnlyList<string>> PendingOptionsAsync(SqlConnection connection, string name, CancellationToken cancellationToken)
    {
        var pending = new List<string>();
        foreach (var option in Options)
        {
            await using var command = SqlServer.Command(connection, $"SELECT COUNT(*) FROM sys.databases WHERE name = @name AND {option.Check};")
                .With("@name", SqlDbType.NVarChar, name, 128);
            if (await command.ExecuteScalarAsync(cancellationToken) is 0)
            {
                pending.Add(option.Name);
            }
        }

        return pending;
    }

    /// <summary>Aborta si la base usa otro collation: cambia qué filas cuentan como duplicadas y no se corrige a posteriori.</summary>
    public static async Task EnforceCollationAsync(SqlConnection connection, string name, TextWriter output, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(connection, """
            SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS NVARCHAR(128)), CAST(SERVERPROPERTY('Collation') AS NVARCHAR(128));
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var (database, server) = (reader.GetString(0), reader.GetString(1));
        if (database != Collation)
        {
            throw new MigrationException(
                "COLLATION_MISMATCH",
                $"{name} uses the collation {database} but the project requires {Collation}. Changing the collation of a database that already "
                + "has data does not change its existing columns, so recreate the database (locally: docker compose down --volumes) and run the migrations again.");
        }

        if (server != Collation)
        {
            await output.WriteLineAsync(
                $"warning: The server collation is {server}, not {Collation}. Temporary tables take the server collation: "
                + "declare their text columns with COLLATE DATABASE_DEFAULT (see docs/database/naming-standard.md).");
        }
    }

    /// <summary>
    /// Crea o actualiza el login de la aplicación en cada arranque: la contraseña de .env es la fuente de verdad.
    /// </summary>
    public static async Task ProvisionLoginAsync(SqlConnection master, SqlConnection database, AppLogin login, CancellationToken cancellationToken)
    {
        // CREATE LOGIN no admite parámetros: el nombre y la contraseña se incrustan con QUOTENAME
        await using (var server = SqlServer.Command(master, """
            DECLARE @quotedUser NVARCHAR(130) = QUOTENAME(@user);
            DECLARE @quotedPassword NVARCHAR(260) = QUOTENAME(@password, '''');
            DECLARE @statement NVARCHAR(MAX) = CASE
              WHEN EXISTS (SELECT 1 FROM sys.server_principals WHERE name = @user)
                THEN N'ALTER LOGIN ' + @quotedUser + N' WITH PASSWORD = N' + @quotedPassword + N';'
              ELSE N'CREATE LOGIN ' + @quotedUser + N' WITH PASSWORD = N' + @quotedPassword + N', CHECK_POLICY = OFF;'
            END;
            EXEC sys.sp_executesql @statement;
            """).With("@user", SqlDbType.NVarChar, login.User, 128).With("@password", SqlDbType.NVarChar, login.Password, 128))
        {
            await server.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var user = SqlServer.Command(database, """
            DECLARE @statement NVARCHAR(MAX) = N'CREATE USER ' + QUOTENAME(@user) + N' FOR LOGIN ' + QUOTENAME(@user) + N';';
            IF DATABASE_PRINCIPAL_ID(@user) IS NULL EXEC sys.sp_executesql @statement;
            """).With("@user", SqlDbType.NVarChar, login.User, 128))
        {
            await user.ExecuteNonQueryAsync(cancellationToken);
        }

        await GrantRolesAsync(database, login.User, cancellationToken);
    }

    /// <summary>
    /// En Azure SQL Database la cuenta es un usuario contenido: su contraseña vive en la propia base y no hace falta un login en
    /// <c>master</c> (ADR-0047).
    /// </summary>
    public static async Task ProvisionContainedUserAsync(SqlConnection database, AppLogin login, CancellationToken cancellationToken)
    {
        await using (var user = SqlServer.Command(database, """
            DECLARE @quotedUser NVARCHAR(130) = QUOTENAME(@user);
            DECLARE @quotedPassword NVARCHAR(260) = QUOTENAME(@password, '''');
            DECLARE @statement NVARCHAR(MAX) = CASE
              WHEN DATABASE_PRINCIPAL_ID(@user) IS NULL THEN N'CREATE USER ' ELSE N'ALTER USER '
            END + @quotedUser + N' WITH PASSWORD = N' + @quotedPassword + N';';
            EXEC sys.sp_executesql @statement;
            """).With("@user", SqlDbType.NVarChar, login.User, 128).With("@password", SqlDbType.NVarChar, login.Password, 128))
        {
            await user.ExecuteNonQueryAsync(cancellationToken);
        }

        await GrantRolesAsync(database, login.User, cancellationToken);
    }

    /// <summary>
    /// La aplicación lee y escribe tablas solo por los roles <c>shopcart_reader</c> y <c>shopcart_writer</c>; el REVOKE retira de las
    /// bases existentes el EXECUTE de cuando había procedimientos y los DENY de esquema antiguos, que vencen a los GRANT de los roles.
    /// </summary>
    private static async Task GrantRolesAsync(SqlConnection database, string name, CancellationToken cancellationToken)
    {
        await using var command = SqlServer.Command(database, """
            DECLARE @quotedUser NVARCHAR(130) = QUOTENAME(@user);
            DECLARE @statement NVARCHAR(MAX) = N'';
            IF DATABASE_PRINCIPAL_ID(N'shopcart_reader') IS NOT NULL
              SET @statement += N'ALTER ROLE shopcart_reader ADD MEMBER ' + @quotedUser + N';';
            IF DATABASE_PRINCIPAL_ID(N'shopcart_writer') IS NOT NULL
              SET @statement += N'ALTER ROLE shopcart_writer ADD MEMBER ' + @quotedUser + N';';
            SET @statement += N'REVOKE EXECUTE, SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo FROM ' + @quotedUser + N';';
            EXEC sys.sp_executesql @statement;
            """).With("@user", SqlDbType.NVarChar, name, 128);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
