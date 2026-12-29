using System.Collections.Concurrent;

namespace ShopCart.WebKernel.RateLimiting;

/// <summary>Ventana fija en memoria. Las ventanas vencidas se barren al pasar el tiempo para que el diccionario no crezca sin límite.</summary>
public sealed class MemoryRateLimitStore : IRateLimitStore
{
    private readonly ConcurrentDictionary<string, RateLimitHit> _windows = new();
    private long _nextSweep;

    public RateLimitHit Hit(string key, TimeSpan window, DateTimeOffset now)
    {
        Sweep(window, now);
        return _windows.AddOrUpdate(
            key,
            static (_, hit) => new RateLimitHit(1, hit.Now + hit.Window),
            static (_, current, hit) => current.ResetAt > hit.Now ? current with { Count = current.Count + 1 } : new RateLimitHit(1, hit.Now + hit.Window),
            (Window: window, Now: now));
    }

    // Solo barre quien gana el turno; las demás solicitudes no esperan. Una ventana que otra acaba de renovar no se quita
    private void Sweep(TimeSpan window, DateTimeOffset now)
    {
        var due = Interlocked.Read(ref _nextSweep);
        if (now.UtcTicks < due || Interlocked.CompareExchange(ref _nextSweep, now.UtcTicks + window.Ticks, due) != due)
        {
            return;
        }

        foreach (var stored in _windows)
        {
            if (stored.Value.ResetAt <= now)
            {
                _windows.TryRemove(stored);
            }
        }
    }
}
