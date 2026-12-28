using ShopCart.WebKernel;

namespace ShopCart.Identity.Infrastructure;

/// <summary>
/// Tope de cálculos de contraseña a la vez. Cada Argon2id ocupa un núcleo y 19 MiB mientras dura: sin tope, una avalancha de inicios de
/// sesión desde muchas direcciones gasta la memoria del proceso, y el límite de peticiones (por dirección) no la frena. Con un turno por
/// núcleo no se calcula más despacio; quien no consigue turno a tiempo recibe un 503 y reintenta.
/// </summary>
internal sealed class HashingGate(int slots, TimeSpan patience) : IDisposable
{
    public static readonly TimeSpan DefaultPatience = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _slots = new(slots, slots);

    public async Task<T> RunAsync<T>(Func<Task<T>> hashing, CancellationToken cancellationToken)
    {
        if (!await _slots.WaitAsync(patience, cancellationToken))
        {
            throw new ServiceBusyException("No password hashing slot became free in time.");
        }

        try
        {
            return await hashing();
        }
        finally
        {
            _slots.Release();
        }
    }

    public void Dispose() => _slots.Dispose();
}
