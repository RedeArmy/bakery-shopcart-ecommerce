using ShopCart.SharedKernel;

namespace ShopCart.Host.Tests;

/// <summary>Un reloj que falla: sirve para provocar un error inesperado en un endpoint real.</summary>
internal sealed class FailingClock : IClock
{
    public DateTimeOffset UtcNow => throw new InvalidOperationException("secret internal detail");
}
