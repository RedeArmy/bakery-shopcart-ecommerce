namespace ShopCart.WebKernel.RateLimiting;

/// <summary>Contador de una ventana: cuántas solicitudes lleva y cuándo se reinicia.</summary>
public readonly record struct RateLimitHit(int Count, DateTimeOffset ResetAt);

/// <summary>
/// Contadores de este proceso. Con varias réplicas cada una cuenta lo suyo y el tope grueso de nginx lo compensa (ADR-0010); las
/// políticas sensibles se cuentan además en <see cref="ISharedRateLimitStore"/>.
/// </summary>
public interface IRateLimitStore
{
    RateLimitHit Hit(string key, TimeSpan window, DateTimeOffset now);
}

/// <summary>Contadores que comparten todas las réplicas, para las políticas que protegen de adivinar o de abusar.</summary>
public interface ISharedRateLimitStore
{
    Task<RateLimitHit> HitAsync(string key, TimeSpan window, DateTimeOffset now, CancellationToken cancellationToken);
}
