using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Working days and business days by the employee's work week, rest day and the year's public holidays.</summary>
public static class SgWorkCalendar
{
    /// <summary>The month's working days as MOM's incomplete-month formula counts them: public holidays stay in, so the holidays never change the count.</summary>
    public static decimal WorkingDays(SgWorkWeek week, DayOfWeek restDay, DateTime month, IReadOnlyList<SgPublicHoliday> holidays)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        return WorkingDaysBetween(week, restDay, first, first.AddMonths(1).AddDays(-1), holidays);
    }

    /// <summary>Working days from one date to the other, both included, the half day of a 5½-day week counting 0.5.</summary>
    public static decimal WorkingDaysBetween(SgWorkWeek week, DayOfWeek restDay, DateTime from, DateTime to, IReadOnlyList<SgPublicHoliday> holidays)
    {
        decimal days = 0m;
        for (DateTime day = from.Date; day <= to.Date; day = day.AddDays(1))
            days += DayShare(week, restDay, day);
        return days;
    }

    /// <summary>The month's last working day that isn't a public holiday, which is the default pay date.</summary>
    public static DateTime LastWorkingDay(SgWorkWeek week, DayOfWeek restDay, DateTime month, IReadOnlyList<SgPublicHoliday> holidays)
    {
        HashSet<DateTime> holidaysOff = HolidaysOff(week, restDay, holidays);
        var first = new DateTime(month.Year, month.Month, 1);
        DateTime last = first.AddMonths(1).AddDays(-1);
        for (DateTime day = last; day >= first; day = day.AddDays(-1))
        {
            if (DayShare(week, restDay, day) > 0m && !holidaysOff.Contains(day))
                return day;
        }

        return last;
    }

    /// <summary>The date itself when it is Monday to Friday and not a holiday, else the next such day.</summary>
    public static DateTime NextBusinessDay(DateTime date, IReadOnlyList<SgPublicHoliday> holidays)
    {
        // Singapore's Holidays Act makes the Monday a public holiday when a holiday falls on a Sunday.
        HashSet<DateTime> holidaysOff = HolidaysOff(SgWorkWeek.FiveDays, DayOfWeek.Sunday, holidays);
        DateTime day = date.Date;
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || holidaysOff.Contains(day))
            day = day.AddDays(1);
        return day;
    }

    /// <summary>Whether the day is a paid public holiday on one of the pattern's working days, counting a holiday moved off the rest day.</summary>
    public static bool IsHoliday(SgWorkWeek week, DayOfWeek restDay, DateTime date, IReadOnlyList<SgPublicHoliday> holidays) =>
        HolidaysOff(week, restDay, holidays).Contains(date.Date);

    /// <summary>5, 5.5 or 6.</summary>
    public static decimal DaysAWeek(SgWorkWeek week) => week switch
    {
        SgWorkWeek.FiveAndHalfDays => 5.5m,
        SgWorkWeek.SixDays => 6m,
        _ => 5m,
    };

    /// <summary>1 for a full working day, 0.5 for the half day of a 5½-day week, 0 for the rest day and a 5-day week's day off.</summary>
    private static decimal DayShare(SgWorkWeek week, DayOfWeek restDay, DateTime day)
    {
        if (day.DayOfWeek == restDay)
            return 0m;

        // The sixth working day is Saturday, or Sunday for someone whose rest day is Saturday.
        DayOfWeek sixthDay = restDay == DayOfWeek.Saturday ? DayOfWeek.Sunday : DayOfWeek.Saturday;
        if (day.DayOfWeek != sixthDay)
            return 1m;

        return week switch
        {
            SgWorkWeek.SixDays => 1m,
            SgWorkWeek.FiveAndHalfDays => 0.5m,
            _ => 0m,
        };
    }

    /// <summary>Each holiday that falls on a working day, and each holiday on the rest day moved to the next working day that isn't already a holiday.</summary>
    private static HashSet<DateTime> HolidaysOff(SgWorkWeek week, DayOfWeek restDay, IReadOnlyList<SgPublicHoliday> holidays)
    {
        List<DateTime> dates = holidays.Select(h => h.Date.Date).Distinct().Order().ToList();
        HashSet<DateTime> off = dates.Where(d => DayShare(week, restDay, d) > 0m).ToHashSet();
        foreach (DateTime onRestDay in dates.Where(d => d.DayOfWeek == restDay))
        {
            DateTime day = onRestDay.AddDays(1);
            while (DayShare(week, restDay, day) == 0m || off.Contains(day))
                day = day.AddDays(1);
            off.Add(day);
        }

        return off;
    }
}
