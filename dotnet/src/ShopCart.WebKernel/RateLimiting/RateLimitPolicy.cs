namespace ShopCart.WebKernel.RateLimiting;

/// <summary>
/// Una política de límite: cuántas solicitudes admite cada cliente en una ventana. El nombre separa los contadores de políticas distintas.
/// Con <paramref name="PerAccount"/> cuenta cada cuenta autenticada por separado y, sin sesión, cada dirección; sin él, cada dirección.
/// Con <paramref name="VisitorHeader"/>, quien no tiene sesión pero manda esa cabecera cuenta por su valor (el token del carrito del visitante).
/// Con <paramref name="Shared"/> el límite es uno para todas las réplicas, no uno por cada una.
/// </summary>
public sealed record RateLimitPolicy(string Name, int Limit, TimeSpan Window, bool PerAccount = false, string? VisitorHeader = null, bool Shared = false);
