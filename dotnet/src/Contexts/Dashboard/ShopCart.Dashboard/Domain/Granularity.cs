namespace ShopCart.Dashboard.Domain;

/// <summary>El tamaño de los periodos del reporte de ventas.</summary>
internal enum Granularity
{
    Day,
    Week,
    Month,
}

internal static class GranularityExtensions
{
    public static readonly IReadOnlyList<string> Names = ["day", "week", "month"];

    public static Granularity Parse(string name) => name switch
    {
        "week" => Granularity.Week,
        "month" => Granularity.Month,
        _ => Granularity.Day,
    };

    /// <summary>El primer día del periodo que contiene al día: el mismo día, el lunes de su semana o el primero de su mes (<c>FU_Dashboard_PeriodStart</c>).</summary>
    public static DateOnly PeriodStart(this Granularity granularity, DateOnly day) => granularity switch
    {
        Granularity.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)),
        Granularity.Month => new DateOnly(day.Year, day.Month, 1),
        _ => day,
    };

    public static DateOnly Next(this Granularity granularity, DateOnly periodStart) => granularity switch
    {
        Granularity.Week => periodStart.AddDays(7),
        Granularity.Month => periodStart.AddMonths(1),
        _ => periodStart.AddDays(1),
    };
}
