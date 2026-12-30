using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Annual leave: what each pay builds, the balance left and what unused days are paid out at on leaving.</summary>
public static class ZaLeave
{
    /// <summary>The days a pay builds, working days a week times three a year spread over the pays, to four decimals.</summary>
    public static decimal BuiltPerPay(decimal daysPerWeek, int periodsInYear, ZaBceaRates r) =>
        Math.Round(daysPerWeek * r.LeaveDaysPerWorkingDay / periodsInYear, 4, MidpointRounding.AwayFromZero);

    /// <summary>The leave the employee had on their start date, plus what the given lines built, less what they took and had paid out.</summary>
    /// <param name="recordedLines">The lines of the recorded pay runs from the start date up to the day; reversals carry negative days, so a voided pay counts for nothing.</param>
    public static decimal Balance(Employee employee, IEnumerable<PayRunLine> recordedLines, DateTime asOf)
    {
        decimal atStart = employee.Za?.LeaveStartDate is { } start && start.Date > asOf.Date ? 0m : employee.Za?.LeaveDaysAtStart ?? 0m;
        return atStart + recordedLines
            .Where(l => l.EmployeeId == employee.Id && l.Za != null)
            .Sum(l => l.Za!.LeaveBuilt - l.Za.LeaveTaken - l.Za.LeavePaidOut);
    }

    /// <summary>The balance on the day from every recorded pay run with a pay date from the employee's leave start date up to the day.</summary>
    public static decimal Balance(CompanyData data, Employee employee, DateTime asOf)
    {
        DateTime from = employee.Za?.LeaveStartDate?.Date ?? DateTime.MinValue;
        IEnumerable<PayRunLine> lines = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= from && r.PayDate.Date <= asOf.Date)
            .SelectMany(r => r.Lines);
        return Balance(employee, lines, asOf);
    }

    /// <summary>A day's pay for leave paid out, the monthly salary over the working days in an average month, unrounded.</summary>
    public static decimal PayoutDayRate(decimal monthlySalary, decimal daysPerWeek) => ZaBcea.DayRate(monthlySalary, PayFrequency.Monthly, daysPerWeek);

    public static decimal Payout(decimal days, decimal monthlySalary, decimal daysPerWeek) =>
        Math.Round(days * PayoutDayRate(monthlySalary, daysPerWeek), 2, MidpointRounding.AwayFromZero);
}
