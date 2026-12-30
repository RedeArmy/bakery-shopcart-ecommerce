using ShopCart.SharedKernel;

namespace ShopCart.Cart.Domain;

/// <summary>Con qué se calcula un plazo: la fecha de entrega, la anticipación del carrito, el momento, lo configurado y si hay
/// alguna cuenta bancaria activa.</summary>
public sealed record PaymentTiming(DateOnly Delivery, int LeadDays, DateTime Now, CheckoutSettings Settings, bool HasBankAccount);

/// <summary>Lo que se le dice a quien compra: por qué no puede elegir el método o, si lo tiene, hasta cuándo puede pagarlo.</summary>
public sealed record KindOffer(string? Reason = null, DateTime? Deadline = null);

/// <summary>Lo que cambia en el checkout según el tipo de pago (ADR-0044).</summary>
public interface IPaymentKindRule
{
    string Kind { get; }

    /// <summary>Si el despliegue lo ofrece; aparte de que el método esté activo.</summary>
    bool Offered => true;

    /// <summary>Si el pago se registra como depósito, con la cuenta bancaria cuando la llamada la envía.</summary>
    bool UsesBankAccount => false;

    /// <summary>Si sus pedidos retienen unidades sin haber pagado nada, y por eso cada persona y cada dirección tienen un tope.</summary>
    bool HoldsStockUnpaid => false;

    KindOffer Offer(PaymentTiming timing) => new();

    /// <summary>Hasta cuándo se puede pagar un pedido que se crea ahora.</summary>
    Result<DateTime> Deadline(PaymentTiming timing);
}

/// <summary>Tarjeta: mientras dura la reserva.</summary>
public sealed class CardKindRule(ICardAvailability card) : IPaymentKindRule
{
    public string Kind => "Card";

    public bool Offered => card.Offered;

    public Result<DateTime> Deadline(PaymentTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        return Result.Success(timing.Now.AddMinutes(timing.Settings.ReservationMinutes));
    }
}

/// <summary>Depósito: necesita una cuenta donde hacerlo; dura lo que deje la fecha de entrega, con un mínimo de horas.</summary>
public sealed class DepositKindRule : IPaymentKindRule
{
    public string Kind => "Deposit";

    public bool UsesBankAccount => true;

    public KindOffer Offer(PaymentTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        if (timing.Delivery < DeliveryWindow.LocalDay(timing.Now).AddDays(timing.LeadDays))
        {
            return new KindOffer("DELIVERY_DATE_TOO_SOON");
        }

        var deadline = Deadline(timing);
        return deadline.IsSuccess ? new KindOffer(Deadline: deadline.Value) : new KindOffer(deadline.Error.Code);
    }

    public Result<DateTime> Deadline(PaymentTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        if (!timing.HasBankAccount)
        {
            return Result.Failure<DateTime>(CheckoutRules.DepositWithoutAccount);
        }

        var deadline = DeliveryWindow.DepositFor(timing.Delivery, timing.LeadDays, timing.Now, timing.Settings);
        return deadline.Minutes < timing.Settings.MinDepositHours * 60
            ? Result.Failure<DateTime>(CheckoutRules.DepositTooLate)
            : Result.Success(deadline.At);
    }
}

/// <summary>Efectivo en la sucursal: hasta que termina el día de la recogida.</summary>
public sealed class CashKindRule : IPaymentKindRule
{
    public string Kind => "Cash";

    public bool HoldsStockUnpaid => true;

    public Result<DateTime> Deadline(PaymentTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        return Result.Success(DeliveryWindow.CashDeadline(timing.Delivery));
    }
}

/// <summary>La regla de cada tipo de pago. Un tipo sin regla es un error de programación: no hereda la de otro.</summary>
public sealed class PaymentKindRules(IEnumerable<IPaymentKindRule> rules)
{
    private readonly Dictionary<string, IPaymentKindRule> _byKind = rules.ToDictionary(rule => rule.Kind, StringComparer.Ordinal);

    public IPaymentKindRule For(string kind) =>
        _byKind.TryGetValue(kind, out var rule) ? rule : throw new InvalidOperationException($"There is no checkout rule for the payment kind '{kind}'.");
}
