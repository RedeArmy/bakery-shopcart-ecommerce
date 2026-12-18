using Microsoft.EntityFrameworkCore;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Las sesiones: las credenciales de una cuenta, sus intentos fallidos y sus tokens de refresco. No mapea entidades: son sentencias
/// parametrizadas de <see cref="SessionStore"/>, porque la cuenta de la aplicación solo puede leer y cambiar de <c>dbo.Users</c> y de
/// <c>dbo.RefreshTokens</c> las columnas que V0034 y V0035 le conceden (nunca el rol ni el hash).
/// </summary>
internal sealed class SessionDbContext(DbContextOptions<SessionDbContext> options) : DbContext(options);
