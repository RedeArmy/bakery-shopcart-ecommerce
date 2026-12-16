using ShopCart.SharedKernel;

namespace ShopCart.Host.Tests;

/// <summary>Un reloj que siempre marca el mismo instante: las pruebas de los reportes lo comparan con el <c>@Now</c> de los procedimientos.</summary>
internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset UtcNow => now;
}
