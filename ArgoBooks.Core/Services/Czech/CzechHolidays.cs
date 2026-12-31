namespace ArgoBooks.Core.Services.Czech;

/// <summary>Czech public holidays as zákon č. 245/2000 Sb. sets them, and the working days a tax deadline falls on.</summary>
public static class CzechHolidays
{
    // The state holidays of § 1 and the other holidays of § 2 that fall on the same date every year.
    private static readonly (int Month, int Day)[] FixedDays =
        [(1, 1), (5, 1), (5, 8), (7, 5), (7, 6), (9, 28), (10, 28), (11, 17), (12, 24), (12, 25), (12, 26)];

    /// <summary>True on a public holiday: the fixed days, Good Friday and Easter Monday.</summary>
    public static bool IsHoliday(DateTime day)
    {
        var date = day.Date;
        if (FixedDays.Contains((date.Month, date.Day)))
            return true;
        var easter = EasterSunday(date.Year);
        return date == easter.AddDays(-2) || date == easter.AddDays(1);
    }

    public static bool IsWorkingDay(DateTime day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    /// <summary>The day itself when it is a working day, else the next one, which is where § 33(4) of the Tax Code moves a deadline.</summary>
    public static DateTime NextWorkingDayFrom(DateTime day)
    {
        var date = day.Date;
        while (!IsWorkingDay(date))
            date = date.AddDays(1);
        return date;
    }

    /// <summary>Easter Sunday in the Gregorian calendar, by the anonymous algorithm (Meeus, Jones and Butcher).</summary>
    public static DateTime EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }
}
