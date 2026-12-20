using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopCart.Host.Tests;

/// <summary>Arranca el Host real en memoria: las pruebas de aceptación recorren la misma tubería que producción.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
        builder
            .UseSetting("JWT_ACCESS_SECRET", TestTokens.Secret)
            .UseSetting("JWT_REFRESH_PEPPER", TestTokens.Pepper)
            .UseSetting("MFA_ENCRYPTION_KEY", TestTokens.MfaKey)
            // Las pruebas no salen a internet: la comprobación de contraseñas filtradas se prueba aparte, con un servicio simulado
            .UseSetting("BREACHED_PASSWORD_CHECK", "off");
}
