using System.Globalization;
using ShopCart.SharedKernel;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>
/// El proveedor local para recorrer el flujo sin cuenta en ninguna pasarela: no cobra nada y devuelve a quien paga a la pantalla de su
/// pedido. No confirma pagos.
/// </summary>
internal sealed class SimulatorGateway : ICardGateway
{
    public Task<Result<HostedCheckout>> CreateCheckoutAsync(CheckoutRequest request, CancellationToken cancellationToken)
    {
        var reference = string.Create(CultureInfo.InvariantCulture, $"sim_{request.PaymentId}");
        return Task.FromResult(Result.Success(new HostedCheckout(reference, $"{request.ReturnUrl}?checkout={reference}")));
    }
}
