using Microsoft.Extensions.Configuration;

namespace ShopCart.WebKernel.Authentication;

/// <summary>
/// Secreto con el que se firma el token de acceso. Es el mismo <c>JWT_ACCESS_SECRET</c> que usa Express: mientras los dos backends
/// conviven, un token emitido por uno lo acepta el otro.
/// </summary>
public sealed class AccessTokenSettings
{
    public const int MinimumSecretLength = 24;

    public string Secret { get; set; } = string.Empty;

    internal static string? Read(IConfiguration configuration) => configuration["JWT_ACCESS_SECRET"] ?? configuration["Jwt:AccessSecret"];
}
