using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Annual leave earned and taken in a leave year, suggested for paying out on leaving.</summary>
/// <param name="Entitlement">The leave a whole leave year gives, in working days.</param>
/// <param name="Earned">The entitlement for the days employed in the leave year, unrounded.</param>
/// <param name="Taken">The holiday days entered on pay runs paid in the leave year.</param>
public sealed record IeLeaveBalance(DateTime YearStart, DateTime YearEnd, decimal Entitlement, decimal Earned, decimal Taken)
{
    /// <summary>The days not taken, rounded to the half day and never below nothing, which the leaving window suggests paying.</summary>
    public decimal Untaken => Math.Max(0m, IeLeave.RoundToHalfDay(Earned - Taken));
}

/// <summary>Annual leave: the entitlement, the leave year, days taken, the untaken days on leaving, and the week's and day's pay holidays are paid at.</summary>
public static class IeLeave
{
    // The holiday pay regulations average varying pay over the 13 weeks before the leave or the leaving.
    private const int AveragingWeeks = 13;

    /// <summary>The leave a leave year gives: the employee window's days, or four working weeks of the employee's working days.</summary>
    public static decimal Entitlement(IeEmployee? ie, IeWageRates rates) => ie?.AnnualLeaveDays ?? rates.AnnualLeaveWeeks * IePay.DaysAWeek(ie);

    /// <summary>The leave year holding the day: the calendar year, or 1 April to 31 March.</summary>
    public static (DateTime Start, DateTime End) LeaveYear(IeLeaveYear year, DateTime day)
    {
        if (year == IeLeaveYear.Calendar)
            return (new DateTime(day.Year, 1, 1), new DateTime(day.Year, 12, 31));

        int startYear = day.Month >= 4 ? day.Year : day.Year - 1;
        return (new DateTime(startYear, 4, 1), new DateTime(startYear + 1, 3, 31));
    }

    /// <summary>The holiday days a line pays: each holiday pay in advance item's days, or its weeks of working days when no days were entered.</summary>
    public static decimal DaysTaken(IePayLine line, decimal workingDaysPerWeek) =>
        line.OtherPay.Where(o => o.Kind == IeOtherPayKind.HolidayPayInAdvance).Sum(o => o.Days != 0m ? o.Days : o.Weeks * workingDaysPerWeek);

    /// <summary>The leave earned and taken in the leave year holding the day, as of that day, from the employee's recorded lines.</summary>
    public static IeLeaveBalance Balance(Employee employee, DateTime asOf, IEnumerable<IeDatedLine> lines, IeWageRates rates)
    {
        IeEmployee? ie = employee.Ie;
        (DateTime start, DateTime end) = LeaveYear(ie?.LeaveYear ?? IeLeaveYear.Calendar, asOf);
        DateTime from = employee.StartDate?.Date is { } started && started > start ? started : start;
        DateTime to = asOf.Date < end ? asOf.Date : end;
        decimal entitlement = Entitlement(ie, rates);
        decimal earned = entitlement * IeWorkCalendar.CalendarDays(from, to) / IeWorkCalendar.CalendarDays(start, end);
        decimal daysAWeek = IePay.DaysAWeek(ie);
        decimal taken = lines.Where(l => l.PayDate.Date >= start && l.PayDate.Date <= end).Sum(l => DaysTaken(l.Line, daysAWeek));
        return new IeLeaveBalance(start, end, entitlement, earned, taken);
    }

    public static decimal RoundToHalfDay(decimal days) => Math.Round(days * 2m, MidpointRounding.AwayFromZero) / 2m;

    /// <summary>Whether the employee's pay varies from week to week, which is an hourly employee with no contracted hours.</summary>
    public static bool HasVariablePay(Employee employee) =>
        employee.PayType == PayType.Hourly && !(employee.Ie?.ContractedHoursPerWeek > 0m);

    /// <summary>A week's pay for set pay: the yearly salary over 52, or the hourly rate times the contracted hours.</summary>
    public static decimal RegularWeekPay(Employee employee, DateTime day)
    {
        decimal rate = IePay.RateOn(employee, day);
        if (employee.PayType != PayType.Hourly)
            return Cents(rate / 52m);
        return Cents(rate * (employee.Ie?.ContractedHoursPerWeek ?? 0m));
    }

    /// <summary>The normal weekly pay holidays are paid at: set pay's week, or for varying pay the average of the 13 weeks before the day, without overtime.</summary>
    public static decimal WeekPay(Employee employee, DateTime day, IEnumerable<IeDatedLine> earlier)
    {
        if (!HasVariablePay(employee))
            return RegularWeekPay(employee, day);

        DateTime from = day.Date.AddDays(-7 * AveragingWeeks);
        decimal pay = earlier.Where(l => l.PayDate.Date >= from && l.PayDate.Date < day.Date)
            .Sum(l => l.Line.Items.Where(CountsForHolidayPay).Sum(i => i.Amount));
        return Cents(pay / AveragingWeeks);
    }

    /// <summary>A day's pay for leave: the week's pay over the working days a week.</summary>
    public static decimal DailyRate(decimal weekPay, decimal workingDaysPerWeek) =>
        workingDaysPerWeek > 0m ? Cents(weekPay / workingDaysPerWeek) : 0m;

    public static decimal DailyRate(Employee employee, DateTime day, IEnumerable<IeDatedLine> earlier) =>
        DailyRate(WeekPay(employee, day, earlier), IePay.DaysAWeek(employee.Ie));

    /// <summary>The pay for a public holiday the employee doesn't work: one fifth of a week's pay, but no more than a day's pay.</summary>
    public static decimal PublicHolidayDayPay(decimal weekPay, decimal workingDaysPerWeek) => Cents(weekPay / Math.Max(5m, workingDaysPerWeek));

    /// <summary>The whole weeks of working days the days cover, rounded up, which untaken leave adds as insurable weeks.</summary>
    public static int WeeksCovered(decimal days, decimal workingDaysPerWeek) =>
        days <= 0m || workingDaysPerWeek <= 0m ? 0 : (int)Math.Ceiling(days / workingDaysPerWeek);

    private static bool CountsForHolidayPay(IePayItemLine item) => !item.IsNotional && item.Kind is
        IePayItemKind.Salary or IePayItemKind.Hours or IePayItemKind.Bonus or IePayItemKind.Commission
        or IePayItemKind.HolidayPayInAdvance or IePayItemKind.SickPay or IePayItemKind.PublicHolidayPay;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
