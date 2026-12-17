using System.Globalization;
using Microsoft.AspNetCore.Http;
using ShopCart.WebKernel.RateLimiting;

namespace ShopCart.WebKernel;

/// <summary>Lo que comparten las rutas que escriben: quién actúa, el identificador de la ruta y su límite de tasa.</summary>
public static class WriteRequests
{
    /// <summary>La política de escrituras autenticadas de docs/api/conventions.md: por cuenta, compartida por todas las rutas.</summary>
    public static readonly RateLimitPolicy Policy = new("write", 60, TimeSpan.FromMinutes(1), PerAccount: true);

    /// <summary>La cuenta que hace el cambio, tal como la dice el token ya validado.</summary>
    public static int ActorId(this HttpContext context) =>
        int.Parse(context.User.FindFirst("sub")!.Value, CultureInfo.InvariantCulture);

    /// <summary>Lee un identificador de la ruta: un entero positivo. Si no lo es, devuelve el fallo de validación.</summary>
    public static IResult? ReadId(HttpContext context, string raw, out int id) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0
            ? null
            : ApiResults.ValidationFailed(context, [new ValidationIssue("id", "id must be a positive integer")]);
}
