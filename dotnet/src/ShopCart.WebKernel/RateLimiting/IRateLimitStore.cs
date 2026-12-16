namespace ShopCart.WebKernel.RateLimiting;

/// <summary>Contador de una ventana: cuántas solicitudes lleva y cuándo se reinicia.</summary>
public readonly record struct RateLimitHit(int Count, DateTimeOffset ResetAt);

/// <summary>
/// Puerto del almacén de contadores. Hoy es en memoria (ADR-0010): con varias réplicas el límite efectivo se multiplica y el tope
/// grueso de nginx lo compensa; otro adaptador bastaría para compartirlo.
/// </summary>
public interface IRateLimitStore
{
    RateLimitHit Hit(string key, TimeSpan window, DateTimeOffset now);
}
