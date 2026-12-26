using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ShopCart.Payments.Domain;

namespace ShopCart.Payments.Infrastructure.Cards;

/// <summary>Un pago con tarjeta con cobro creado, para preguntar a su proveedor por él.</summary>
internal sealed record CardCharge(int PaymentId, byte StatusId, string Provider, string Reference);

/// <summary>
/// Pregunta al proveedor si un cobro está pagado y, si lo está, lo confirma. Lo usan la vuelta del cliente y la conciliación: ninguna
/// de las dos cree a quien llama, solo al proveedor. No hay transacción abierta mientras responde.
/// </summary>
internal sealed partial class CardPaymentCheck(
    PaymentsDbContext database, ReviewWriter payments, IServiceProvider services, ILogger<CardPaymentCheck> log)
{
    public const string NotPaid = "NotPaid";
    public const string Unavailable = "Unavailable";

    public async Task<string> CheckAsync(CardCharge charge, Confirmation by, DateTime now, CancellationToken cancellationToken)
    {
        if (charge.StatusId == 3)
        {
            return ReviewRules.AlreadyApproved;
        }

        // El cobro lo tiene quien lo creó, aunque el proveedor activo haya cambiado
        var read = await services.GetRequiredKeyedService<ICardGateway>(charge.Provider).ReadCheckoutAsync(charge.Reference, cancellationToken);
        if (!read.IsSuccess)
        {
            CouldNotRead(log, charge.PaymentId, read.Error.Message);
            return Unavailable;
        }

        if (!read.Value.Paid)
        {
            return NotPaid;
        }

        decimal? amount = read.Value.Currency == "GTQ" ? read.Value.AmountCents / 100m : null;
        var result = await database.Database.CreateExecutionStrategy().ExecuteAsync(async cancel =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(cancel);
            var outcome = await payments.ConfirmCardAsync(charge.PaymentId, amount, by, now, cancel);
            await database.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return outcome;
        }, cancellationToken);
        if (result is null or ReviewRules.Orphan)
        {
            NeedsAttention(log, charge.PaymentId, result ?? CardEventWriter.AmountMismatch);
        }

        return result ?? CardEventWriter.AmountMismatch;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The card checkout of payment {PaymentId} could not be read: {Reason}")]
    private static partial void CouldNotRead(ILogger logger, int paymentId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "The card payment {PaymentId} needs attention: {Result}")]
    private static partial void NeedsAttention(ILogger logger, int paymentId, string result);
}
