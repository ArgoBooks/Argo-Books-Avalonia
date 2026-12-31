using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>A pay's statutory sick days checked against the year's allowance and the service needed.</summary>
/// <param name="DaysBefore">The sick days paid earlier in the calendar year.</param>
/// <param name="ServiceCompleteOn">The first day the employee has 13 weeks' service; null when no start date is recorded.</param>
/// <param name="BeforeService">The sick days fall before the 13 weeks' service statutory sick pay needs.</param>
public sealed record IeSickPayCheck(decimal DaysThisPay, decimal DaysBefore, int DaysPerYear, DateTime? ServiceCompleteOn, bool BeforeService)
{
    public decimal DaysThisYear => DaysBefore + DaysThisPay;

    /// <summary>The year's sick days go past the statutory allowance of 5.</summary>
    public bool OverAllowance => DaysThisYear > DaysPerYear;
}

/// <summary>Statutory sick pay: 70% of normal daily pay up to the daily cap, for up to 5 days a calendar year after 13 weeks' service.</summary>
public static class IeSickPay
{
    /// <summary>The sick days a line pays: its sick pay items' days, or the line's sick days when it has no sick pay item.</summary>
    public static decimal DaysOn(IePayLine line)
    {
        List<IeOtherPayItem> items = [.. line.OtherPay.Where(o => o.Kind == IeOtherPayKind.SickPay)];
        return items.Count > 0 ? items.Sum(o => o.Days) : line.SickDays;
    }

    /// <summary>The sick days paid in the calendar year, a void's reversal taking its days back off.</summary>
    public static decimal DaysUsed(IEnumerable<IeDatedLine> lines, int year) =>
        lines.Where(l => l.PayDate.Year == year).Sum(l => DaysOn(l.Line));

    /// <summary>The first day the employee has the service statutory sick pay needs; null when no start date is recorded.</summary>
    public static DateTime? ServiceCompleteOn(DateTime? startDate, IeSickPayRates rates) => startDate?.Date.AddDays(7 * rates.ServiceWeeks);

    /// <summary>Normal daily pay, unrounded: set pay's week over the working days a week, or for varying pay the average daily pay of the 13 weeks before the first sick day, without overtime or commission.</summary>
    public static decimal NormalDailyPay(Employee employee, DateTime firstSickDay, IEnumerable<IeDatedLine> earlier, IeSickPayRates rates)
    {
        decimal daysAWeek = IePay.DaysAWeek(employee.Ie);
        if (!IeLeave.HasVariablePay(employee))
            return IeLeave.RegularWeekPay(employee, firstSickDay) / daysAWeek;

        DateTime from = firstSickDay.Date.AddDays(-7 * rates.AveragingWeeks);
        decimal pay = earlier.Where(l => l.PayDate.Date >= from && l.PayDate.Date < firstSickDay.Date)
            .Sum(l => l.Line.Items.Where(CountsForSickPay).Sum(i => i.Amount));
        return rates.AveragingWeeks > 0 ? pay / (rates.AveragingWeeks * daysAWeek) : 0m;
    }

    /// <summary>A sick day's statutory pay: 70% of normal daily pay to the cent, no more than the daily cap.</summary>
    public static decimal DailyRate(decimal normalDailyPay, IeSickPayRates rates) =>
        Math.Min(Math.Round(normalDailyPay * rates.Percent / 100m, 2, MidpointRounding.AwayFromZero), rates.DailyCap);

    /// <param name="firstSickDay">The first day the pay's sick days can fall on, which the service is measured to.</param>
    /// <param name="earlier">The employee's recorded pays before this one, which the year's days are counted from.</param>
    public static IeSickPayCheck Check(Employee employee, decimal daysThisPay, DateTime firstSickDay, DateTime payDate, IEnumerable<IeDatedLine> earlier, IeSickPayRates rates)
    {
        DateTime? complete = ServiceCompleteOn(employee.StartDate, rates);
        return new IeSickPayCheck(daysThisPay, DaysUsed(earlier, payDate.Year), rates.DaysPerYear, complete, complete is { } on && firstSickDay.Date < on);
    }

    /// <summary>The review warnings: past the year's 5 days (holding the year's days), and before 13 weeks' service (holding the day it is reached).</summary>
    public static IReadOnlyList<IeNote> Notes(string employeeId, IeSickPayCheck check)
    {
        var notes = new List<IeNote>();
        if (check.DaysThisPay == 0m)
            return notes;
        if (check.OverAllowance)
            notes.Add(new IeNote(IeNoteKind.SickPayOverFiveDays, employeeId, Blocks: false, Amount: check.DaysThisYear));
        if (check.BeforeService)
            notes.Add(new IeNote(IeNoteKind.SickPayBeforeThirteenWeeks, employeeId, Blocks: false, Amount: check.DaysThisPay, Date: check.ServiceCompleteOn));
        return notes;
    }

    private static bool CountsForSickPay(IePayItemLine item) => !item.IsNotional && item.Kind is
        IePayItemKind.Salary or IePayItemKind.Hours or IePayItemKind.HolidayPayInAdvance or IePayItemKind.SickPay or IePayItemKind.PublicHolidayPay;
}
