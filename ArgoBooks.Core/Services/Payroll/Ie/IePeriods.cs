using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Where one pay day sits in the Irish tax year for one employee.</summary>
/// <param name="NormalPayDay">The pay day the pay counts as: the set weekday on or after the pay date, because a pay day brought forward keeps its normal week; monthly pay counts on its own date.</param>
/// <param name="TaxWeek">The income tax week of the normal pay day, 1 to 53; week 1 is 1 to 7 January.</param>
/// <param name="WeekNumber">The week whose figures the pay goes by: the pay's own week when weekly, the even week that ends the fortnight, the last week of the block of four; the pay's tax week when monthly.</param>
/// <param name="PeriodNumber">Revenue's pay period: 1 to 53 weekly, 1 to 27 fortnightly, 1 to 14 four-weekly, 1 to 12 monthly.</param>
/// <param name="PeriodsInYear">The normal pay days in the year on the payroll's schedule: 52 or 53, 26 or 27, 13 or 14, or 12.</param>
/// <param name="CumulativeUnits">The weeks of figures, or months for monthly pay, the cumulative basis gives at this pay, never more than a year's.</param>
/// <param name="UnitsPerPeriod">The weeks of figures one period gives on the week 1 basis: 1, 2 or 4, or 1 month for monthly pay.</param>
/// <param name="IsExtraPayDay">The payroll's 53rd weekly, 27th fortnightly or 14th four-weekly pay day of the year.</param>
/// <param name="IsWeek53">The extra pay day's week 1 figures apply to this employee.</param>
/// <param name="EmploymentPeriod">The pay period of the employment the pay falls in, counted from the start date or 1 January, which emergency tax steps by.</param>
public sealed record IePayPeriod(
    PayFrequency Frequency,
    int TaxYear,
    DateTime NormalPayDay,
    int TaxWeek,
    int WeekNumber,
    int PeriodNumber,
    int PeriodsInYear,
    int CumulativeUnits,
    int UnitsPerPeriod,
    bool IsExtraPayDay,
    bool IsWeek53,
    int EmploymentPeriod);

/// <summary>Irish pay periods: tax weeks and months, period numbers, the year's pay days and week 53, and period figures from the RPN's yearly ones.</summary>
public static class IePeriods
{
    private const int WeeksInYear = 52;
    private const int MonthsInYear = 12;

    /// <summary>The employee's pay period for a pay date.</summary>
    /// <param name="payDays">The payroll's pay days for the frequency; null takes the pay date as a normal pay day.</param>
    /// <param name="employmentStart">The day the employment began, the first of this year's spells when there were several.</param>
    /// <param name="payDayChanged">The payroll's normal pay day was changed this year or last, which rules out week 53.</param>
    public static IePayPeriod For(PayFrequency frequency, DateTime payDate, IePayDays? payDays, DateTime employmentStart, bool payDayChanged = false)
    {
        DayOfWeek weekday = payDays?.Weekday ?? payDate.DayOfWeek;
        DateTime normal = NormalPayDay(frequency, payDate, weekday);
        int taxYear = normal.Year;
        int periodsInYear = MonthsInYear;
        bool isExtra = false;
        bool isWeek53 = false;

        if (frequency != PayFrequency.Monthly)
        {
            IReadOnlyList<DateTime> schedule = PayDays(frequency, taxYear, weekday, payDays?.FirstPayDate ?? normal);
            periodsInYear = schedule.Count;
            isExtra = IsExtra(frequency, normal, schedule);
            isWeek53 = isExtra && !payDayChanged && employmentStart.Date <= schedule[0];
        }

        return new IePayPeriod(
            frequency,
            taxYear,
            normal,
            TaxWeek(normal),
            WeekNumber(frequency, normal),
            PeriodNumber(frequency, normal),
            periodsInYear,
            CumulativeUnits(frequency, normal),
            UnitsPerPeriod(frequency),
            isExtra,
            isWeek53,
            EmploymentPeriod(frequency, normal, employmentStart));
    }

    /// <summary>The income tax week of a date: week 1 is 1 to 7 January and week 53 is 31 December, or 30 and 31 December in a leap year.</summary>
    public static int TaxWeek(DateTime date) => (date.DayOfYear - 1) / 7 + 1;

    /// <summary>The pay day a pay date counts as: the set weekday on or after it for weekly, fortnightly and four-weekly pay, the date itself for monthly pay.</summary>
    public static DateTime NormalPayDay(PayFrequency frequency, DateTime payDate, DayOfWeek weekday)
    {
        EnsureIrish(frequency);
        DateTime day = payDate.Date;
        return frequency == PayFrequency.Monthly ? day : day.AddDays(((int)weekday - (int)day.DayOfWeek + 7) % 7);
    }

    /// <summary>The week whose figures a normal pay day goes by; monthly pay gives its tax week.</summary>
    public static int WeekNumber(PayFrequency frequency, DateTime normalPayDay)
    {
        int weeks = UnitsPerPeriod(frequency);
        return CeilingDivide(TaxWeek(normalPayDay), weeks) * weeks;
    }

    /// <summary>Revenue's pay period number for a normal pay day.</summary>
    public static int PeriodNumber(PayFrequency frequency, DateTime normalPayDay) => frequency switch
    {
        PayFrequency.Weekly => TaxWeek(normalPayDay),
        PayFrequency.Biweekly => CeilingDivide(TaxWeek(normalPayDay), 2),
        PayFrequency.FourWeekly => CeilingDivide(TaxWeek(normalPayDay), 4),
        PayFrequency.Monthly => normalPayDay.Month,
        _ => throw NotIrish(frequency),
    };

    /// <summary>The weeks, or months for monthly pay, of figures the cumulative basis gives at a normal pay day, capped at the year's.</summary>
    public static int CumulativeUnits(PayFrequency frequency, DateTime normalPayDay) =>
        frequency == PayFrequency.Monthly ? normalPayDay.Month : Math.Min(WeekNumber(frequency, normalPayDay), WeeksInYear);

    /// <summary>The weeks of figures one period is made of, or 1 month for monthly pay.</summary>
    public static int UnitsPerPeriod(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => 1,
        PayFrequency.Biweekly => 2,
        PayFrequency.FourWeekly => 4,
        PayFrequency.Monthly => 1,
        _ => throw NotIrish(frequency),
    };

    /// <summary>The most units of figures a year gives: 52 weeks, or 12 months for monthly pay.</summary>
    public static int UnitsInYear(PayFrequency frequency) => frequency == PayFrequency.Monthly ? MonthsInYear : WeeksInYear;

    /// <summary>The year's normal weekly, fortnightly or four-weekly pay days on the set weekday, fortnights and four-week blocks counted from any pay day in the cycle.</summary>
    /// <param name="cycleDay">A normal pay day of the cycle, such as the first pay date in setup; null starts from the year's first set weekday.</param>
    public static IReadOnlyList<DateTime> PayDays(PayFrequency frequency, int taxYear, DayOfWeek weekday, DateTime? cycleDay = null)
    {
        if (frequency == PayFrequency.Monthly)
        {
            throw new ArgumentException("Monthly pay days follow the month, not a weekday cycle.", nameof(frequency));
        }

        int step = 7 * UnitsPerPeriod(frequency);
        DateTime yearStart = new(taxYear, 1, 1);
        DateTime anchor = NormalPayDay(frequency, cycleDay ?? yearStart, weekday);
        int offset = ((anchor - yearStart).Days % step + step) % step;

        List<DateTime> days = [];
        for (DateTime day = yearStart.AddDays(offset); day.Year == taxYear; day = day.AddDays(step))
        {
            days.Add(day);
        }

        return days;
    }

    /// <summary>The normal pay days in the year: 12 for monthly pay, otherwise the schedule's count.</summary>
    public static int PeriodsInYear(PayFrequency frequency, int taxYear, DayOfWeek weekday, DateTime? cycleDay = null) =>
        frequency == PayFrequency.Monthly ? MonthsInYear : PayDays(frequency, taxYear, weekday, cycleDay).Count;

    /// <summary>True for the payroll's 53rd weekly, 27th fortnightly or 14th four-weekly pay day, which falls in week 53.</summary>
    public static bool IsExtraPayDay(PayFrequency frequency, DateTime normalPayDay, DayOfWeek weekday, DateTime? cycleDay = null) =>
        frequency != PayFrequency.Monthly && IsExtra(frequency, normalPayDay.Date, PayDays(frequency, normalPayDay.Year, weekday, cycleDay));

    /// <summary>The period of the employment a normal pay day falls in, counted in the employee's frequency from the start date, or from 1 January for an employment from an earlier year.</summary>
    public static int EmploymentPeriod(PayFrequency frequency, DateTime normalPayDay, DateTime employmentStart)
    {
        DateTime yearStart = new(normalPayDay.Year, 1, 1);
        DateTime from = employmentStart.Date < yearStart ? yearStart : employmentStart.Date;
        if (from > normalPayDay.Date)
        {
            return 1;
        }

        if (frequency == PayFrequency.Monthly)
        {
            return normalPayDay.Month - from.Month + 1;
        }

        return CeilingDivide(TaxWeek(normalPayDay) - TaxWeek(from) + 1, UnitsPerPeriod(frequency));
    }

    /// <summary>One week's figure, or one month's for monthly pay, from a yearly credit or cut-off, rounded by the edition's rule.</summary>
    public static decimal Unit(decimal yearly, PayFrequency frequency, IePeriodRounding rounding)
    {
        decimal share = yearly / UnitsInYear(frequency);
        return rounding == IePeriodRounding.Up
            ? Math.Round(share, 2, MidpointRounding.ToPositiveInfinity)
            : Math.Round(share, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>One period's figure: the rounded weekly figure times 1, 2 or 4, or the rounded monthly figure.</summary>
    public static decimal PeriodFigure(decimal yearly, PayFrequency frequency, IePeriodRounding rounding) =>
        Unit(yearly, frequency, rounding) * UnitsPerPeriod(frequency);

    /// <summary>The figure for a number of weeks or months: that many times the rounded weekly or monthly figure.</summary>
    public static decimal Cumulative(decimal yearly, PayFrequency frequency, int units, IePeriodRounding rounding) =>
        Unit(yearly, frequency, rounding) * units;

    /// <summary>The weeks, or months for monthly pay, holiday pay in advance adds, from the weeks it covers rounded to whole units.</summary>
    public static int AdvanceUnits(PayFrequency frequency, decimal weeks)
    {
        if (weeks <= 0m)
        {
            return 0;
        }

        decimal units = frequency == PayFrequency.Monthly ? weeks * MonthsInYear / WeeksInYear : weeks;
        return (int)Math.Round(units, MidpointRounding.AwayFromZero);
    }

    /// <summary>The units of figures an earlier pay line took, holiday pay in advance included, which a later pay this year never goes below.</summary>
    public static int UnitsUsed(IePayLine line)
    {
        int units = line.Frequency == PayFrequency.Monthly ? line.PeriodNumber : Math.Min(line.WeekNumber, WeeksInYear);
        if (line.IsWeek53 || line.IsFinal)
        {
            return units;
        }

        decimal advanceWeeks = line.OtherPay.Where(o => o.Kind == IeOtherPayKind.HolidayPayInAdvance).Sum(o => o.Weeks);
        return Math.Min(units + AdvanceUnits(line.Frequency, advanceWeeks), UnitsInYear(line.Frequency));
    }

    private static bool IsExtra(PayFrequency frequency, DateTime normalPayDay, IReadOnlyList<DateTime> schedule) =>
        schedule.Count == ExtraCount(frequency) && schedule[^1] == normalPayDay && TaxWeek(normalPayDay) == 53;

    private static int ExtraCount(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => 53,
        PayFrequency.Biweekly => 27,
        PayFrequency.FourWeekly => 14,
        _ => throw NotIrish(frequency),
    };

    private static void EnsureIrish(PayFrequency frequency)
    {
        if (!IeFrequencies.IsIrish(frequency))
        {
            throw NotIrish(frequency);
        }
    }

    private static NotSupportedException NotIrish(PayFrequency frequency) => new($"Irish payroll has no {frequency} pay.");

    private static int CeilingDivide(int value, int divisor) => (value + divisor - 1) / divisor;
}
