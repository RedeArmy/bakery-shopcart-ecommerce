namespace ShopCart.Dashboard.Domain;

/// <summary>
/// El rango de días de un reporte, en hora de Guatemala (UTC-6, sin horario de verano desde 2006): del primer al último día, ambos
/// incluidos. Equivale a <c>dbo.FU_Dashboard_Range</c>: sin fechas son los últimos 30 días; con una sola, la otra se completa.
/// </summary>
internal readonly record struct ReportRange(DateOnly From, DateOnly To)
{
    private static readonly TimeSpan GuatemalaOffset = TimeSpan.FromHours(-6);

    private const int MaxDays = 3660;
    private const int MaxPeriods = 400;

    /// <summary>El primer instante del rango en UTC: la medianoche del primer día en Guatemala.</summary>
    public DateTime FromUtc => LocalMidnightInUtc(From);

    /// <summary>El primer instante después del rango en UTC: la medianoche que sigue al último día en Guatemala.</summary>
    public DateTime ToUtc => LocalMidnightInUtc(To.AddDays(1));

    public static ReportRange Resolve(DateOnly? from, DateOnly? to, DateTimeOffset now)
    {
        var last = to ?? DateOnly.FromDateTime(now.ToOffset(GuatemalaOffset).DateTime);
        return new ReportRange(from ?? last.AddDays(-29), last);
    }

    /// <summary>El día de Guatemala al que pertenece un instante UTC.</summary>
    public static DateOnly LocalDay(DateTime utc) => DateOnly.FromDateTime(utc + GuatemalaOffset);

    /// <summary>Lo que los procedimientos rechazaban con el 50400 en el resumen, las categorías y los productos: al revés o de más de diez años.</summary>
    public string? Violation() =>
        From > To || To.DayNumber - From.DayNumber > MaxDays
            ? "From must not be after To and the range cannot exceed ten years."
            : null;

    /// <summary>Lo que rechazaba el reporte por periodo: al revés, o con más de 400 periodos de la granularidad pedida.</summary>
    public string? Violation(Granularity granularity)
    {
        if (From > To)
        {
            return "From must not be after To.";
        }

        return Periods(granularity) > MaxPeriods
            ? "The range has more than 400 periods; use a coarser granularity or a shorter range."
            : null;
    }

    public int Periods(Granularity granularity)
    {
        var first = granularity.PeriodStart(From);
        var last = granularity.PeriodStart(To);
        return granularity switch
        {
            Granularity.Day => last.DayNumber - first.DayNumber + 1,
            Granularity.Week => (last.DayNumber - first.DayNumber) / 7 + 1,
            _ => ((last.Year - first.Year) * 12) + last.Month - first.Month + 1,
        };
    }

    private static DateTime LocalMidnightInUtc(DateOnly day) =>
        DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - GuatemalaOffset, DateTimeKind.Utc);
}
