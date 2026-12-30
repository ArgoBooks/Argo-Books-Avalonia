using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>South African pay days: the day payroll setup names, moved off weekends and public holidays, and the weekly or fortnightly period it closes.</summary>
public static class ZaPayDays
{
    public static bool IsWorkingDay(DateTime day, IReadOnlyCollection<DateTime> holidays) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Any(h => h.Date == day.Date);

    /// <summary>The day itself when it is a working day, otherwise the nearest working day before it, or after it when the business pays late.</summary>
    public static DateTime Move(DateTime day, IReadOnlyCollection<DateTime> holidays, bool toDayAfter)
    {
        DateTime moved = day.Date;
        while (!IsWorkingDay(moved, holidays))
        {
            moved = moved.AddDays(toDayAfter ? 1 : -1);
        }

        return moved;
    }

    public static DateTime Move(DateTime day, IReadOnlyCollection<DateTime> holidays, ZaPayDayMove move) =>
        Move(day, holidays, move == ZaPayDayMove.WorkingDayAfter);

    /// <summary>The month's pay date for a pay day of 1 to 31 (past the month's end means its last day), or 0 for the last working day.</summary>
    public static DateTime MonthlyPayDate(int year, int month, int payDay, IReadOnlyCollection<DateTime> holidays, bool toDayAfter)
    {
        // A monthly pay stays in its month, so its tax year and EMP201 month stay right: a move forward out of the month steps back instead.
        DateTime nominal = NominalMonthly(year, month, payDay);
        DateTime moved = Move(nominal, holidays, payDay != 0 && toDayAfter);
        return moved.Month == nominal.Month ? moved : Move(nominal, holidays, false);
    }

    public static DateTime MonthlyPayDate(int year, int month, int payDay, IReadOnlyCollection<DateTime> holidays, ZaPayDayMove move) =>
        MonthlyPayDate(year, month, payDay, holidays, move == ZaPayDayMove.WorkingDayAfter);

    /// <summary>The seven days ending on the set weekly pay day, before any move for a weekend or holiday.</summary>
    public static (DateTime Start, DateTime End) WeekEnding(DateTime nominalPayDay) => (nominalPayDay.Date.AddDays(-6), nominalPayDay.Date);

    /// <summary>The fourteen days ending on the set fortnightly pay day, before any move for a weekend or holiday.</summary>
    public static (DateTime Start, DateTime End) FortnightEnding(DateTime nominalPayDay) => (nominalPayDay.Date.AddDays(-13), nominalPayDay.Date);

    /// <summary>The first set pay day after the given date (the last run's period end), before any move; a monthly pay day of 0 gives the month's last day.</summary>
    public static DateTime NextNominalPayDay(DateTime after, PayFrequency frequency, int monthlyPayDay, DayOfWeek weeklyPayDay, DateTime? fortnightFirstPayDay)
    {
        DateTime from = after.Date;
        switch (frequency)
        {
            case PayFrequency.Weekly:
                return from.AddDays(((int)weeklyPayDay - (int)from.DayOfWeek + 6) % 7 + 1);

            case PayFrequency.Biweekly:
                DateTime first = fortnightFirstPayDay?.Date
                    ?? throw new ZaPayrollNotSupportedException("Fortnightly pay needs the first fortnightly pay day in payroll setup.");
                int fortnights = (int)Math.Floor((from - first).TotalDays / 14) + 1;
                return first.AddDays(14 * fortnights);

            case PayFrequency.Monthly:
                DateTime thisMonth = NominalMonthly(from.Year, from.Month, monthlyPayDay);
                DateTime nextMonth = from.AddMonths(1);
                return thisMonth > from ? thisMonth : NominalMonthly(nextMonth.Year, nextMonth.Month, monthlyPayDay);

            default:
                throw new ZaPayrollNotSupportedException(ZaTaxYear.NoTwiceMonthlyTables);
        }
    }

    /// <summary>The first pay day payroll setup names after the given date (the last run's period end), before any move.</summary>
    public static DateTime NextNominalPayDay(DateTime after, PayFrequency frequency, ZaPayrollSetup setup) =>
        NextNominalPayDay(after, frequency, setup.MonthlyPayDay, setup.WeeklyPayDay, setup.FortnightFirstPayDay);

    private static DateTime NominalMonthly(int year, int month, int payDay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(payDay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payDay, 31);
        int last = DateTime.DaysInMonth(year, month);
        return new DateTime(year, month, payDay == 0 ? last : Math.Min(payDay, last));
    }
}
