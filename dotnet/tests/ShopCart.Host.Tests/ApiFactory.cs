using Microsoft.AspNetCore.Mvc.Testing;

namespace ShopCart.Host.Tests;

/// <summary>Arranca el Host real en memoria: las pruebas de aceptación recorren la misma tubería que producción.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
}
