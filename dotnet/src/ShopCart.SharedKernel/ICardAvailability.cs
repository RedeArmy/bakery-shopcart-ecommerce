namespace ShopCart.SharedKernel;

/// <summary>Si el despliegue ofrece tarjeta (ADR-0042). Lo decide pagos; el carrito solo pregunta.</summary>
public interface ICardAvailability
{
    bool Offered { get; }
}
