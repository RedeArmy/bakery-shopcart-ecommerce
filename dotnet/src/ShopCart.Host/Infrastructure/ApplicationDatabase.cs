namespace ShopCart.Host.Infrastructure;

/// <summary>
/// El único sitio que resuelve la cadena de la cuenta de la aplicación. Lo hace al usarla y no al registrar: las pruebas sustituyen la
/// configuración después.
/// </summary>
internal sealed class ApplicationDatabase(IConfiguration configuration)
{
    public string ConnectionString => DatabaseSettings.ConnectionString(configuration);
}
