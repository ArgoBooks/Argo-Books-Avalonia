using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>When CPF, the IR21, the IR8A and an IR21 directive's tax are due, and the interest on CPF paid late.</summary>
public static class SgDueDays
{
    /// <summary>The 14th of the month after the wage month, or the next working day when it is a weekend or public holiday.</summary>
    public static DateTime CpfDue(SgCpfRates cpf, DateTime wageMonth, IReadOnlyList<SgPublicHoliday> holidays)
    {
        DateTime nextMonth = FirstOfNextMonth(wageMonth);
        int day = Math.Clamp(cpf.DueDayOfNextMonth, 1, DateTime.DaysInMonth(nextMonth.Year, nextMonth.Month));
        return NextBusinessDay(nextMonth.AddDays(day - 1), holidays);
    }

    /// <summary>IRAS wants the IR21 at least one month before the last day.</summary>
    public static DateTime Ir21Due(DateTime lastDay) => lastDay.Date.AddMonths(-1);

    /// <summary>The IR8A for an income year is due in the year after it.</summary>
    public static DateTime Ir8aDue(SgIr8aRules ir8a, int year) => new(year + 1, ir8a.DueMonth, ir8a.DueDay);

    public static DateTime DirectivePayBy(SgIr21Rules ir21, DateTime directiveOn) => directiveOn.Date.AddDays(ir21.DirectivePayDays);

    /// <summary>CPF Board's interest on CPF paid after the due date, for each month late from the 1st after the wage month, a part month by its days; without holidays the due date moves off weekends only.</summary>
    public static decimal LateInterest(SgCpfRates cpf, decimal cpfAmount, DateTime wageMonth, DateTime paidOn,
        IReadOnlyList<SgPublicHoliday>? holidays = null)
    {
        if (cpfAmount <= 0) return 0m;

        DateTime paid = paidOn.Date;
        if (paid <= CpfDue(cpf, wageMonth, holidays ?? [])) return 0m;

        DateTime lateFrom = FirstOfNextMonth(wageMonth);
        int wholeMonths = (paid.Year - lateFrom.Year) * 12 + paid.Month - lateFrom.Month;
        int daysInPaymentMonth = DateTime.DaysInMonth(paid.Year, paid.Month);
        int daysLateInPaymentMonth = paid.Day - 1;

        // Dividing once at the end keeps an exact whole-dollar amount from coming out a fraction short.
        decimal interest = cpfAmount * cpf.LateInterestMonthlyPercent * (wholeMonths * daysInPaymentMonth + daysLateInPaymentMonth)
            / (100m * daysInPaymentMonth);
        return Math.Max(Math.Floor(interest), cpf.LateInterestMinimum);
    }

    private static DateTime FirstOfNextMonth(DateTime month) => new DateTime(month.Year, month.Month, 1).AddMonths(1);

    private static DateTime NextBusinessDay(DateTime date, IReadOnlyList<SgPublicHoliday> holidays)
    {
        HashSet<DateTime> closed = ClosedDays(holidays);
        DateTime day = date.Date;
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || closed.Contains(day))
        {
            day = day.AddDays(1);
        }

        return day;
    }

    // The Holidays Act makes the day after a Sunday holiday a public holiday too, unless that day already is one.
    private static HashSet<DateTime> ClosedDays(IReadOnlyList<SgPublicHoliday> holidays)
    {
        HashSet<DateTime> listed = holidays.Select(h => h.Date.Date).ToHashSet();
        HashSet<DateTime> closed = [.. listed];
        foreach (DateTime sunday in listed.Where(d => d.DayOfWeek == DayOfWeek.Sunday))
        {
            DateTime observed = sunday.AddDays(1);
            while (listed.Contains(observed))
            {
                observed = observed.AddDays(1);
            }

            closed.Add(observed);
        }

        return closed;
    }
}
