namespace ShopCart.WebKernel.RateLimiting;

/// <summary>Ventana fija en memoria. Las ventanas vencidas se barren al pasar el tiempo para que el diccionario no crezca sin límite.</summary>
public sealed class MemoryRateLimitStore : IRateLimitStore
{
    private readonly Dictionary<string, RateLimitHit> _windows = [];
    private readonly Lock _gate = new();
    private DateTimeOffset _lastSweep = DateTimeOffset.MinValue;

    public RateLimitHit Hit(string key, TimeSpan window, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (now - _lastSweep > window)
            {
                foreach (var expired in _windows.Where(stored => stored.Value.ResetAt <= now).Select(stored => stored.Key).ToList())
                {
                    _windows.Remove(expired);
                }

                _lastSweep = now;
            }

            var hit = _windows.TryGetValue(key, out var current) && current.ResetAt > now
                ? current with { Count = current.Count + 1 }
                : new RateLimitHit(1, now + window);
            _windows[key] = hit;
            return hit;
        }
    }
}
