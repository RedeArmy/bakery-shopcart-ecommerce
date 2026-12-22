using System.Globalization;
using Microsoft.Data.SqlClient;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Cadena de conexión de la cuenta de la aplicación. Usa las mismas variables DB_* que el backend Express, de modo que la pila
/// tiene una sola configuración de base de datos; <c>ConnectionStrings:ShopCart</c> la reemplaza (pruebas, desarrollo local).
/// </summary>
internal static class DatabaseSettings
{
    public const string ConnectionStringName = "ShopCart";

    private const int DefaultCommandTimeoutSeconds = 15;
    private const int DefaultMaxPoolSize = 50;

    public static string ConnectionString(IConfiguration configuration)
    {
        var explicitString = configuration.GetConnectionString(ConnectionStringName);
        if (!string.IsNullOrWhiteSpace(explicitString))
        {
            return explicitString;
        }

        var host = configuration["DB_HOST"];
        var password = configuration["DB_APP_PASSWORD"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "The database is not configured: set ConnectionStrings:ShopCart, or DB_HOST, DB_NAME, DB_APP_USER and DB_APP_PASSWORD.");
        }

        // El constructor escapa los valores: una contraseña con ';' o '=' no puede alterar el resto de la cadena
        return new SqlConnectionStringBuilder
        {
            DataSource = $"{host},{configuration["DB_PORT"] ?? "1433"}",
            InitialCatalog = configuration["DB_NAME"] ?? "ShopCart",
            UserID = configuration["DB_APP_USER"] ?? "shopcart_app",
            Password = password,
            TrustServerCertificate = bool.TryParse(configuration["DB_TRUST_SERVER_CERTIFICATE"], out var trust) && trust,
            ApplicationName = "shopcart-dotnet-api",
            // Un fallo de red o un reinicio breve de la base se reintenta al abrir la conexión; pasado ese margen falla rápido
            ConnectTimeout = 15,
            ConnectRetryCount = 3,
            ConnectRetryInterval = 3,
            // Una consulta que espera más de esto casi siempre espera un bloqueo: mejor un 503 que una petición colgada
            CommandTimeout = Number(configuration["DB_COMMAND_TIMEOUT_SECONDS"], DefaultCommandTimeoutSeconds),
            // El tope de conexiones de este proceso. Con R réplicas el servidor recibe R veces este número (docker/README.md)
            MaxPoolSize = Number(configuration["DB_MAX_POOL_SIZE"], DefaultMaxPoolSize),
        }.ConnectionString;
    }

    // Un valor ausente, ilegible o no positivo usa el predeterminado: un 0 sería «sin límite», justo lo contrario de lo que se quiere
    private static int Number(string? configured, int fallback) =>
        int.TryParse(configured, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : fallback;
}
