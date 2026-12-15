using Microsoft.AspNetCore.Http;

namespace ShopCart.Architecture.Tests.Fixtures;

/// <summary>Tipo que rompe la regla a propósito: demuestra que las reglas de arquitectura sí detectan una violación.</summary>
public static class ViolatingType
{
    public static int StatusOf(HttpContext context) => context.Response.StatusCode;
}
