using Microsoft.Data.SqlClient;

namespace ShopCart.Host.Infrastructure;

/// <summary>
/// Cadena de conexión de la cuenta de la aplicación. Usa las mismas variables DB_* que el backend Express, de modo que la pila
/// tiene una sola configuración de base de datos; <c>ConnectionStrings:ShopCart</c> la reemplaza (pruebas, desarrollo local).
/// </summary>
internal static class DatabaseSettings
{
    public const string ConnectionStringName = "ShopCart";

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
        }.ConnectionString;
    }
}
