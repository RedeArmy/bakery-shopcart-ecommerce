using System.Globalization;
using System.Text.RegularExpressions;

namespace ShopCart.Migrator;

/// <summary>Login de la aplicación: lee y escribe tablas solo por los roles y no puede tocar el esquema (ADR-0002, ADR-0032).</summary>
internal sealed record AppLogin(string User, string Password);

/// <summary>Contraseñas de las cuentas de demostración; nunca se versionan, salen del .env local (docs/operations/test-accounts.md).</summary>
internal sealed record SeedPasswords(string Admin, string Operator, string Customer);

/// <summary>La conexión y lo que hay que hacer, leídos del entorno. Las migraciones necesitan DDL, así que se usa el login sa.</summary>
internal sealed partial record MigratorSettings(
    string Host, int Port, string User, string Password, string Database, bool TrustServerCertificate, AppLogin? AppLogin, SeedPasswords? Seed)
{
    // QUOTENAME admite como máximo 128 caracteres: la contraseña se incrusta con ella en CREATE LOGIN
    private const int PasswordMaxLength = 128;
    private const int AppPasswordMinLength = 8;

    // Mismo mínimo que la API para registrar una contraseña
    private const int SeedPasswordMinLength = 10;

    // Las bases de pruebas son de tSQLt: sus datos usan los mismos correos que las cuentas de demostración
    public bool IsTestDatabase => Database.EndsWith("_CI", StringComparison.Ordinal);

    public static MigratorSettings From(IReadOnlyDictionary<string, string> env)
    {
        var password = Read(env, "MIGRATION_PASSWORD") ?? Read(env, "MSSQL_SA_PASSWORD")
            ?? throw new ConfigurationException("Set MSSQL_SA_PASSWORD (or MIGRATION_PASSWORD): the migrations need DDL permissions.");

        var database = Read(env, "DB_NAME") ?? "ShopCart";
        if (!Identifier().IsMatch(database))
        {
            throw new ConfigurationException($"DB_NAME \"{database}\" is not a valid database name.");
        }

        // MIGRATION_PORT permite migrar desde el equipo anfitrión, donde DB_HOST de .env (el nombre del servicio) no resuelve
        var rawPort = Read(env, "MIGRATION_PORT") ?? Read(env, "DB_PORT") ?? "1433";
        if (!int.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            throw new ConfigurationException($"The port must be a number between 1 and 65535, got \"{rawPort}\".");
        }

        return new MigratorSettings(
            Read(env, "MIGRATION_HOST") ?? Read(env, "DB_HOST") ?? "localhost",
            port,
            Read(env, "MIGRATION_USER") ?? "sa",
            password,
            database,
            Read(env, "DB_TRUST_SERVER_CERTIFICATE") != "false",
            ReadAppLogin(env),
            ReadSeed(env));
    }

    // Una variable vacía vale como no definida: compose define así las que no se rellenan
    private static string? Read(IReadOnlyDictionary<string, string> env, string name) =>
        env.TryGetValue(name, out var value) && value.Length > 0 ? value : null;

    private static AppLogin? ReadAppLogin(IReadOnlyDictionary<string, string> env)
    {
        if (Read(env, "DB_APP_PASSWORD") is not { } password)
        {
            return null;
        }

        var user = Read(env, "DB_APP_USER") ?? "shopcart_app";
        if (!Identifier().IsMatch(user))
        {
            throw new ConfigurationException($"DB_APP_USER \"{user}\" is not a valid login name.");
        }

        if (password.Length is < AppPasswordMinLength or > PasswordMaxLength)
        {
            throw new ConfigurationException($"DB_APP_PASSWORD must have between {AppPasswordMinLength} and {PasswordMaxLength} characters.");
        }

        return new AppLogin(user, password);
    }

    private static SeedPasswords? ReadSeed(IReadOnlyDictionary<string, string> env)
    {
        var flag = Read(env, "SEED_DEMO_DATA") ?? "false";
        if (flag == "false")
        {
            return null;
        }

        if (flag != "true")
        {
            throw new ConfigurationException($"SEED_DEMO_DATA must be true or false, got \"{flag}\".");
        }

        // Nunca se escribe el valor de una contraseña en el mensaje: solo el nombre de la variable
        string Password(string variable)
        {
            var value = Read(env, variable)
                ?? throw new ConfigurationException($"{variable} is empty: npm run up generates it in .env when SEED_DEMO_DATA is true.");
            return value.Length is >= SeedPasswordMinLength and <= PasswordMaxLength
                ? value
                : throw new ConfigurationException($"{variable} must have between {SeedPasswordMinLength} and {PasswordMaxLength} characters.");
        }

        return new SeedPasswords(Password("SEED_ADMIN_PASSWORD"), Password("SEED_OPERATOR_PASSWORD"), Password("SEED_CUSTOMER_PASSWORD"));
    }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]{0,63}$")]
    private static partial Regex Identifier();
}
