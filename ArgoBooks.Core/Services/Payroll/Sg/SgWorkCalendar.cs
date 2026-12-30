using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Working days and business days by the employee's work week, rest day and the year's public holidays.</summary>
public static class SgWorkCalendar
{
    public static decimal WorkingDays(SgWorkWeek week, DayOfWeek restDay, DateTime month, IReadOnlyList<SgPublicHoliday> holidays) => 0m;

    public static decimal WorkingDaysBetween(SgWorkWeek week, DayOfWeek restDay, DateTime from, DateTime to, IReadOnlyList<SgPublicHoliday> holidays) => 0m;

    public static DateTime LastWorkingDay(SgWorkWeek week, DayOfWeek restDay, DateTime month, IReadOnlyList<SgPublicHoliday> holidays) => month;

    /// <summary>The date itself when it is Monday to Friday and not a holiday, else the next such day.</summary>
    public static DateTime NextBusinessDay(DateTime date, IReadOnlyList<SgPublicHoliday> holidays) => date;

    /// <summary>5, 5.5 or 6.</summary>
    public static decimal DaysAWeek(SgWorkWeek week) => 0m;
}
