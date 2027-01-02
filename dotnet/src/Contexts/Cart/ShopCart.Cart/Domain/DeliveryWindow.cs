namespace ShopCart.Cart.Domain;

/// <summary>Los plazos configurables del cobro, con los valores que se usan cuando la configuración no los trae.</summary>
public sealed record CheckoutSettings(
    int ReservationMinutes = 15, int MinDepositHours = 2, int DepositReservationHours = 24, int MaxDeliveryDaysAhead = 60,
    int MaxOpenCashOrders = 2, int MaxCashOrderUnits = 20, int MaxCashDaysAhead = 15,
    int ClosedWeekdays = 0, int MaxOrdersPerDay = 0);

/// <summary>Hasta cuándo se puede pagar con depósito y los minutos que quedan, que pueden ser negativos.</summary>
public sealed record DepositDeadline(DateTime At, int Minutes);

/// <summary>
/// Las fechas que define el sistema (ADR-0016), con las mismas reglas que <c>FU_Payments_DepositWindow</c> y
/// <c>FU_Checkout_EstimatedDeliveryDate</c>. Los instantes son UTC; los días son de Guatemala (UTC-6, sin horario de verano).
/// </summary>
public static class DeliveryWindow
{
    private static readonly TimeSpan GuatemalaOffset = TimeSpan.FromHours(-6);

    // Cuántos días después de la primera fecha posible se busca una que deje tiempo para pagar
    private const int SearchDays = 7;

    public static DateOnly LocalDay(DateTime utc) => DateOnly.FromDateTime(utc + GuatemalaOffset);

    /// <summary>La medianoche en que empieza un día de Guatemala, en UTC.</summary>
    public static DateTime StartOf(DateOnly day) => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - GuatemalaOffset, DateTimeKind.Utc);

    /// <summary>La menor entre las horas configuradas y el comienzo del día de entrega menos la anticipación del producto.</summary>
    /// <summary>
    /// La última fecha que se acepta, contada desde la primera posible. Sin ella, un pedido en efectivo fechado a años vista retiene sus
    /// unidades hasta entonces.
    /// </summary>
    public static DateOnly LatestDate(int leadDays, DateTime now, CheckoutSettings settings) =>
        LocalDay(now).AddDays(leadDays + settings.MaxDeliveryDaysAhead);

    /// <summary>
    /// La última fecha que se acepta pagando en efectivo: no hay adelanto, así que las unidades no se apartan por mucho tiempo.
    /// </summary>
    public static DateOnly LatestCashDate(int leadDays, DateTime now, CheckoutSettings settings) =>
        LocalDay(now).AddDays(leadDays + settings.MaxCashDaysAhead);

    public static DepositDeadline DepositFor(DateOnly delivery, int leadDays, DateTime now, CheckoutSettings settings)
    {
        var maximum = now.AddHours(settings.DepositReservationHours);
        var cap = StartOf(delivery).AddDays(-leadDays);
        var at = cap < maximum ? cap : maximum;
        // Como DATEDIFF(MINUTE): cuenta los cambios de minuto, no los minutos completos
        return new DepositDeadline(at, (int)(MinuteOf(at) - MinuteOf(now)));
    }

    /// <summary>
    /// La primera fecha abierta y con cupo que respeta la anticipación y deja tiempo para pagar; si ninguna cercana lo deja, la primera
    /// abierta. Si no queda ninguna, la primera posible, que al crear el pedido se rechaza con su motivo.
    /// </summary>
    public static DateOnly EstimatedDate(int leadDays, DateTime now, CheckoutSettings settings, ProductionCalendar calendar)
    {
        var earliest = LocalDay(now).AddDays(leadDays);
        var latest = LatestDate(leadDays, now, settings);
        DateOnly? first = null;
        var examined = 0;
        for (var candidate = earliest; candidate <= latest && examined <= SearchDays; candidate = candidate.AddDays(1))
        {
            if (calendar.Refusal(candidate) is not null)
            {
                continue;
            }

            first ??= candidate;
            examined++;
            if (DepositFor(candidate, leadDays, now, settings).Minutes >= settings.MinDepositHours * 60)
            {
                return candidate;
            }
        }

        return first ?? earliest;
    }

    /// <summary>El efectivo se cobra en la sucursal: vale hasta que termina el día estimado.</summary>
    public static DateTime CashDeadline(DateOnly delivery) => StartOf(delivery.AddDays(1));

    private static long MinuteOf(DateTime instant) => instant.Ticks / TimeSpan.TicksPerMinute;
}
