using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>Lo que se le pide cobrar al proveedor: un solo importe por el total del pedido, en GTQ.</summary>
internal sealed record CheckoutRequest(int PaymentId, string OrderNumber, long AmountCents, DateTime ExpiresAt, Uri ReturnUrl);

/// <summary>El cobro alojado: su identificador en el proveedor y la página donde paga el cliente.</summary>
internal sealed record HostedCheckout(string Reference, string Url);

/// <summary>
/// El puerto del proveedor de tarjeta (ADR-0042). Hoy solo crea el cobro; la verificación del webhook, la consulta y el reembolso
/// entran con quien los use.
/// </summary>
internal interface ICardGateway
{
    /// <summary>Pedir dos veces el cobro del mismo pago devuelve el mismo cobro.</summary>
    /// <returns>El cobro, o por qué el proveedor no lo creó: un texto sin datos de la persona ni credenciales, solo para el registro.</returns>
    Task<Result<HostedCheckout>> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken);
}
