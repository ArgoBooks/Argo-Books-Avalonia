using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Working days in a pay period and the part of it an employee was employed, with public holidays counted as working days.</summary>
public static class IeWorkCalendar
{
    /// <summary>The share of a working day the day counts for: Monday to Friday share the first five working days a week, Saturday the sixth and Sunday the seventh.</summary>
    public static decimal DayShare(DateTime day, decimal workingDaysPerWeek)
    {
        decimal days = Math.Clamp(workingDaysPerWeek, 0m, 7m);
        return day.DayOfWeek switch
        {
            DayOfWeek.Saturday => Math.Clamp(days - 5m, 0m, 1m),
            DayOfWeek.Sunday => Math.Clamp(days - 6m, 0m, 1m),
            _ => Math.Min(days, 5m) / 5m,
        };
    }

    /// <summary>Working days from one date to the other, both included; a public holiday on a working day counts, so January 2027 has 21.</summary>
    public static decimal WorkingDays(DateTime from, DateTime to, decimal workingDaysPerWeek = 5m)
    {
        decimal days = 0m;
        for (DateTime day = from.Date; day <= to.Date; day = day.AddDays(1))
            days += DayShare(day, workingDaysPerWeek);
        return days;
    }

    /// <summary>The days of the period from the start date to the last day; null when the employee wasn't employed in it.</summary>
    public static (DateTime From, DateTime To)? Employed(DateTime periodStart, DateTime periodEnd, DateTime? startDate, DateTime? lastDay)
    {
        DateTime from = startDate?.Date is { } started && started > periodStart.Date ? started : periodStart.Date;
        DateTime to = lastDay?.Date is { } left && left < periodEnd.Date ? left : periodEnd.Date;
        return to >= from ? (from, to) : null;
    }

    /// <summary>The working days of the period the employee was employed, which a new starter's or a leaver's salary is paid for.</summary>
    public static decimal EmployedWorkingDays(DateTime periodStart, DateTime periodEnd, DateTime? startDate, DateTime? lastDay, decimal workingDaysPerWeek = 5m) =>
        Employed(periodStart, periodEnd, startDate, lastDay) is { } employed ? WorkingDays(employed.From, employed.To, workingDaysPerWeek) : 0m;

    /// <summary>The employee's last day: the end date, or the leaving window's last day; null for someone staying.</summary>
    public static DateTime? LastDay(Employee employee) => employee.EndDate?.Date ?? employee.Ie?.Leaving?.LastDay.Date;

    /// <summary>The public holidays from one date to the other, both included, which a pay run can offer public holiday pay for.</summary>
    public static IReadOnlyList<IePublicHoliday> PublicHolidays(DateTime from, DateTime to, IePayrollRateTable rates) =>
        [.. rates.Holidays.Where(h => h.Date.Date >= from.Date && h.Date.Date <= to.Date).OrderBy(h => h.Date)];

    /// <summary>Calendar days from one date to the other, both included; zero when the end is before the start.</summary>
    public static int CalendarDays(DateTime from, DateTime to) => Math.Max(0, (to.Date - from.Date).Days + 1);
}
