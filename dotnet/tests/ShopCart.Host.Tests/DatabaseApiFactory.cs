using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopCart.Host.Tests;

/// <summary>El Host real apuntando a la base de pruebas con el esquema completo.</summary>
public sealed class DatabaseApiFactory(string connectionString) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder
            .UseSetting("ConnectionStrings:ShopCart", connectionString)
            .UseSetting("JWT_ACCESS_SECRET", TestTokens.Secret)
            .UseSetting("JWT_REFRESH_PEPPER", TestTokens.Pepper);
}
