namespace ShopCart.WebKernel.RateLimiting;

/// <summary>Una política de límite: cuántas solicitudes admite cada cliente en una ventana. El nombre separa los contadores de políticas distintas.</summary>
public sealed record RateLimitPolicy(string Name, int Limit, TimeSpan Window);
