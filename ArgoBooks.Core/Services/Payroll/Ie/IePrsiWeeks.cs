using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The PRSI contribution weeks, seven days each from 1 January with the 53rd cut short by 31 December, and the insurable weeks a pay counts.</summary>
public static class IePrsiWeeks
{
    /// <summary>The first day of each of the year's PRSI weeks: 1 January and every 7 days after.</summary>
    public static IReadOnlyList<DateTime> WeekStarts(int year)
    {
        var starts = new List<DateTime>();
        for (var start = new DateTime(year, 1, 1); start.Year == year; start = start.AddDays(7))
            starts.Add(start);
        return starts;
    }

    /// <summary>The PRSI week of the year a day falls in, from 1 to 53.</summary>
    public static int WeekNumber(DateTime day) => (day.DayOfYear - 1) / 7 + 1;

    public static DateTime WeekStart(DateTime day) => new DateTime(day.Year, 1, 1).AddDays((WeekNumber(day) - 1) * 7);

    /// <summary>The last day of the PRSI week holding the day, which for week 53 is 31 December.</summary>
    public static DateTime WeekEnd(DateTime day)
    {
        DateTime end = WeekStart(day).AddDays(6);
        return end.Year == day.Year ? end : new DateTime(day.Year, 12, 31);
    }

    /// <summary>The insurable weeks of one pay: the frequency's fixed count from the rates (1, 2 or 4), or for monthly pay the weeks <see cref="InMonth"/> counts in the pay date's month.</summary>
    public static int InPeriod(IePrsiRates rates, PayFrequency frequency, DateTime payDate, DateTime? employedFrom = null, DateTime? employedTo = null)
    {
        IePrsiFrequencyRates bands = rates.For(frequency)
            ?? throw new ArgumentException($"The PRSI rates have no bands for {frequency} pay.", nameof(frequency));
        return bands.InsurableWeeks ?? InMonth(payDate.Year, payDate.Month, employedFrom, employedTo);
    }

    /// <summary>The PRSI weeks that begin in the month and include a day of employment, plus the week holding a start date in the month when that week began the month before.</summary>
    public static int InMonth(int year, int month, DateTime? employedFrom = null, DateTime? employedTo = null)
    {
        var first = new DateTime(year, month, 1);
        DateTime last = first.AddMonths(1).AddDays(-1);
        DateTime from = employedFrom?.Date ?? DateTime.MinValue;
        DateTime to = employedTo?.Date ?? DateTime.MaxValue;

        int weeks = WeekStarts(year).Count(start => start >= first && start <= last && start <= to && WeekEnd(start) >= from);
        // SW14 awards a contribution for each week or part of one in employment, and no earlier pay counted that week.
        if (from >= first && from <= last && from <= to && WeekStart(from) < first)
            weeks++;
        return weeks;
    }
}
