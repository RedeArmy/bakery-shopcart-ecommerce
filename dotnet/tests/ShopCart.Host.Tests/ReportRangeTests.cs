using ShopCart.Dashboard.Domain;
using Shouldly;

namespace ShopCart.Host.Tests;

/// <summary>El rango de días de un reporte en hora de Guatemala (UTC-6) y los periodos en que se agrupa, sin base de datos.</summary>
public sealed class ReportRangeTests
{
    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("2026-03-31T18:00:00Z", "2026-03-02", "2026-03-31")]
    // A las 05:59:59 UTC todavía es el día anterior en Guatemala; a las 06:00:00 ya es el siguiente
    [InlineData("2026-04-01T05:59:59Z", "2026-03-02", "2026-03-31")]
    [InlineData("2026-04-01T06:00:00Z", "2026-03-03", "2026-04-01")]
    [InlineData("2026-01-01T03:00:00Z", "2025-12-02", "2025-12-31")]
    public void Without_dates_it_covers_the_30_days_that_end_today_in_Guatemala(string now, string from, string to)
    {
        var range = ReportRange.Resolve(null, null, DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));

        range.From.ShouldBe(Day(from));
        range.To.ShouldBe(Day(to));
    }

    [Fact]
    public void With_one_date_the_other_is_completed_from_it()
    {
        var now = new DateTimeOffset(2026, 3, 31, 18, 0, 0, TimeSpan.Zero);

        ReportRange.Resolve(null, Day("2026-03-15"), now).From.ShouldBe(Day("2026-02-14"));
        ReportRange.Resolve(Day("2026-03-10"), null, now).To.ShouldBe(Day("2026-03-31"));
    }

    [Fact]
    public void The_range_goes_from_midnight_of_the_first_day_to_midnight_after_the_last_one_in_Guatemala()
    {
        var range = new ReportRange(Day("2026-03-01"), Day("2026-03-31"));

        range.FromUtc.ShouldBe(new DateTime(2026, 3, 1, 6, 0, 0, DateTimeKind.Utc));
        range.ToUtc.ShouldBe(new DateTime(2026, 4, 1, 6, 0, 0, DateTimeKind.Utc));
    }

    [Theory]
    [InlineData("2026-03-02T05:59:59.999Z", "2026-03-01")]
    [InlineData("2026-03-02T06:00:00Z", "2026-03-02")]
    public void An_instant_belongs_to_the_day_it_is_in_Guatemala(string instant, string day) =>
        ReportRange.LocalDay(DateTime.Parse(instant, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal))
            .ShouldBe(Day(day));

    [Theory]
    [InlineData("2026-03-01", "2026-03-31", null)]
    [InlineData("2026-03-05", "2026-03-05", null)]
    [InlineData("2026-03-05", "2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    // 3660 días de distancia es lo más que se admite; uno más ya pasa de los diez años
    [InlineData("2016-02-22", "2026-03-01", null)]
    [InlineData("2016-02-21", "2026-03-01", "From must not be after To and the range cannot exceed ten years.")]
    public void The_range_cannot_be_reversed_or_longer_than_ten_years(string from, string to, string? message) =>
        new ReportRange(Day(from), Day(to)).Violation().ShouldBe(message);

    [Theory]
    [InlineData("2026-03-01", "2026-03-31", "day", 31)]
    [InlineData("2026-03-01", "2026-03-31", "week", 6)]
    [InlineData("2026-03-02", "2026-03-08", "week", 1)]
    [InlineData("2026-01-31", "2026-02-01", "month", 2)]
    [InlineData("2025-12-15", "2026-02-15", "month", 3)]
    public void It_counts_the_periods_the_range_touches(string from, string to, string granularity, int periods) =>
        new ReportRange(Day(from), Day(to)).Periods(GranularityExtensions.Parse(granularity)).ShouldBe(periods);

    [Theory]
    [InlineData("2025-01-01", "2026-03-31", "day", "The range has more than 400 periods; use a coarser granularity or a shorter range.")]
    [InlineData("2025-02-25", "2026-03-31", "day", null)]
    [InlineData("2025-02-24", "2026-03-31", "day", "The range has more than 400 periods; use a coarser granularity or a shorter range.")]
    [InlineData("2025-01-01", "2026-03-31", "week", null)]
    [InlineData("2026-03-05", "2026-03-01", "day", "From must not be after To.")]
    public void The_sales_by_period_refuse_a_reversed_range_and_more_than_400_periods(string from, string to, string granularity, string? message) =>
        new ReportRange(Day(from), Day(to)).Violation(GranularityExtensions.Parse(granularity)).ShouldBe(message);

    [Theory]
    [InlineData("day", "2026-03-04", "2026-03-04")]
    // El lunes es el primer día de la semana: el domingo pertenece a la semana que termina en él
    [InlineData("week", "2026-03-02", "2026-03-02")]
    [InlineData("week", "2026-03-01", "2026-02-23")]
    [InlineData("week", "2026-03-08", "2026-03-02")]
    [InlineData("month", "2026-03-31", "2026-03-01")]
    public void A_period_starts_on_the_day_the_month_or_the_Monday(string granularity, string day, string start) =>
        GranularityExtensions.Parse(granularity).PeriodStart(Day(day)).ShouldBe(Day(start));

    [Theory]
    [InlineData("day", "2026-03-31", "2026-04-01")]
    [InlineData("week", "2026-03-30", "2026-04-06")]
    [InlineData("month", "2026-01-01", "2026-02-01")]
    [InlineData("month", "2026-12-01", "2027-01-01")]
    public void The_next_period_starts_after_the_previous_one(string granularity, string start, string next) =>
        GranularityExtensions.Parse(granularity).Next(Day(start)).ShouldBe(Day(next));

    [Theory]
    [InlineData("day", 0)]
    [InlineData("week", 1)]
    [InlineData("month", 2)]
    [InlineData("other", 0)]
    public void It_reads_the_names_of_the_contract_and_day_is_the_default(string name, int granularity) =>
        ((int)GranularityExtensions.Parse(name)).ShouldBe(granularity);

    [Theory]
    [InlineData(0L, 0, 0L)]
    [InlineData(100L, 0, 0L)]
    // Un empate exacto se redondea al par: 10.005 → 10.00 y 10.015 → 10.02
    [InlineData(2001L, 2, 1000L)]
    [InlineData(2003L, 2, 1002L)]
    [InlineData(64801L, 9, 7200L)]
    public void The_average_ticket_rounds_half_to_even(long netCents, int orders, long expected) =>
        Cents.Average(netCents, orders).ShouldBe(expected);

    [Theory]
    [InlineData(0L, "0.00")]
    [InlineData(5L, "0.05")]
    [InlineData(76201L, "762.01")]
    [InlineData(-150L, "-1.50")]
    public void An_amount_is_text_with_two_decimals(long cents, string text) => Cents.Text(cents).ShouldBe(text);
}
