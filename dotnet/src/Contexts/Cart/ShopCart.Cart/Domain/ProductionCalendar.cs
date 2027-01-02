using ShopCart.SharedKernel;

namespace ShopCart.Cart.Domain;

/// <summary>
/// Los días en que no se toman pedidos (TD-46): los de la semana en que se cierra, las fechas cerradas y las que ya llenaron su cupo.
/// <paramref name="ClosedWeekdays"/> es una máscara de bits: el bit 0 es el lunes y el 6 el domingo.
/// </summary>
public sealed record ProductionCalendar(int ClosedWeekdays, IReadOnlySet<DateOnly> ClosedDates, IReadOnlySet<DateOnly> FullDates)
{
    /// <summary>Sin días cerrados ni cupo.</summary>
    public static readonly ProductionCalendar Open = new(0, new HashSet<DateOnly>(), new HashSet<DateOnly>());

    /// <summary>El número ISO del día: 1 es el lunes y 7 el domingo.</summary>
    public static int IsoDay(DateOnly day) => (((int)day.DayOfWeek + 6) % 7) + 1;

    /// <summary>Por qué no se toma un pedido para ese día, o nulo si se toma.</summary>
    public DomainError? Refusal(DateOnly day)
    {
        if ((ClosedWeekdays & (1 << (IsoDay(day) - 1))) != 0 || ClosedDates.Contains(day))
        {
            return CheckoutRules.DateClosed;
        }

        return FullDates.Contains(day) ? CheckoutRules.DateFull : null;
    }
}
