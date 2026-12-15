namespace ShopCart.SharedKernel;

/// <summary>El reloj como puerto: el dominio nunca llama a DateTime.UtcNow, así las pruebas controlan el tiempo.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
