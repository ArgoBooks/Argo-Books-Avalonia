using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>A leaver's one-line final pay run, with what the final pay window shows beside it.</summary>
/// <param name="Status">The UIF declaration's employment status code for the reason, such as 06 for resigned.</param>
/// <param name="LeaveDayRate">A day's pay for unused leave, rounded to cents as the window shows it.</param>
/// <param name="LoanOwing">What the staff loans still owe before this pay, which "Recover the rest of the loan" takes.</param>
/// <param name="PapersDue">The day the IRP5, UI-19 and certificate of service are due to the employee.</param>
public sealed record ZaFinalPayDraft(PayRun Run, string Status, DateTime LastDay, decimal LeaveDays, decimal LeaveDayRate, decimal LoanOwing, DateTime PapersDue)
{
    public PayRunLine Line => Run.Lines[0];
}

/// <summary>An approved final pay, which can be taken back with the last day and leaving it wrote on the employee.</summary>
public sealed class ZaFinalPayApproval
{
    private readonly CompanyData _data;
    private readonly Employee _employee;
    private readonly (DateTime? EndDate, ZaLeaving? Leaving) _before;
    private readonly (DateTime? EndDate, ZaLeaving? Leaving) _after;

    internal ZaFinalPayApproval(CompanyData data, PayRun run, Employee employee, IReadOnlyList<Expense> expenses,
        (DateTime? EndDate, ZaLeaving? Leaving) before, (DateTime? EndDate, ZaLeaving? Leaving) after)
    {
        _data = data;
        Run = run;
        _employee = employee;
        Expenses = expenses;
        _before = before;
        _after = after;
    }

    public PayRun Run { get; }

    public IReadOnlyList<Expense> Expenses { get; }

    public void Undo()
    {
        _data.PayRuns.RemoveRecord(Run);
        PayrollService.RemoveWageExpenses(_data, Expenses);
        Set(_before);
    }

    public void Redo()
    {
        _data.PayRuns.RestoreRecord(Run);
        PayrollService.RestoreWageExpenses(_data, Expenses);
        Set(_after);
    }

    private void Set((DateTime? EndDate, ZaLeaving? Leaving) state)
    {
        _employee.EndDate = state.EndDate;
        if (_employee.Za is { } za)
            za.Leaving = state.Leaving;
    }
}

/// <summary>Works out a South African employee's final pay as a one-line run and records their leaving.</summary>
public static class ZaFinalPay
{
    /// <summary>The final pay for the period holding the last day: pay to the last day, the unused leave paid out, any severance from SARS's directive, the rest of the loans when asked, and the whole tax period's calculation.</summary>
    /// <param name="status">The UIF declaration's employment status code for the reason, such as 06 for resigned.</param>
    /// <param name="leaveDays">Days of unused annual leave to pay out.</param>
    public static ZaFinalPayDraft Draft(
        CompanyData data, Employee employee, DateTime lastDay, string status, DateTime payDate, ZaSeverance? severance, bool recoverLoan, decimal leaveDays,
        ZaPayrollService? payroll = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ZaPayrollService service = payroll ?? ZaPayrollService.Shared;
        ZaPayrollRateTable edition = service.EditionFor(payDate);
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        PayFrequency frequency = employee.PayFrequency;
        DateTime last = lastDay.Date;

        // A monthly period is the calendar month whatever day it is paid on, while a week or fortnight ends on its pay day.
        DateTime nominal = frequency == PayFrequency.Monthly ? last : ZaPayDays.NextNominalPayDay(last.AddDays(-1), frequency, setup);
        (DateTime start, DateTime end, _) = service.PeriodFor(nominal, frequency, setup);

        // A period a pay run already paid in full isn't paid again, so the final pay then covers only the day after it.
        if (PaidThrough(data, employee.Id) is { } paidThrough && paidThrough >= last)
        {
            start = paidThrough.AddDays(1);
            end = start;
        }

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = start,
            PeriodEnd = end,
            RateEditionId = edition.EditionId,
            Status = PayRunStatus.Draft,
        };
        PayRunLine line = ZaPayrollService.NewLine(employee, frequency);
        run.Lines.Add(line);

        ZaEmployee za = employee.Za ?? new ZaEmployee();
        decimal hoursPerDay = HoursPerDay(employee, za);
        ZaPayEntries entries = line.Za!.Entries;
        entries.LeavePayoutDays = Math.Max(0m, leaveDays);
        entries.RecoverLoan = recoverLoan;
        entries.Severance = severance is { Amount: not 0m } ? severance : null;
        DateTime workedTo = last < end ? last : end;
        if (employee.PayType == PayType.Hourly)
            entries.OrdinaryHours = workedTo < start ? 0m : Math.Round(WorkingDays(start, workedTo, edition) * hoursPerDay, 2, MidpointRounding.AwayFromZero);

        ZaPayrollService.MarkFinalPay(run, employee.Id, last);
        service.Recalculate(data, run);

        decimal rate = za.PayChanges.Where(c => c.From.Date <= start).MaxBy(c => c.From)?.Rate ?? employee.PayRate;
        decimal dayRate = employee.PayType == PayType.Hourly ? rate * hoursPerDay : ZaLeave.PayoutDayRate(rate / 12m, za.DaysPerWeek);
        decimal loanOwing = ZaPayrollService.LoanBalances(data, employee, run).Values.Sum();
        return new ZaFinalPayDraft(run, status, last, entries.LeavePayoutDays, Math.Round(dayRate, 2, MidpointRounding.AwayFromZero), loanOwing,
            last.AddDays(edition.Due.LeaverDays));
    }

    /// <summary>Records the final pay's run and expenses, and the employee's last day and reason for leaving.</summary>
    public static ZaFinalPayApproval Approve(CompanyData data, PayRun run, Employee employee, string status, DateTime lastDay, ZaPayrollService? payroll = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ZaPayrollService service = payroll ?? ZaPayrollService.Shared;
        ZaEmployee za = employee.Za ??= new ZaEmployee();
        var before = (employee.EndDate, za.Leaving);

        // The window may have approved the run through the service already, which leaves only its expenses to find.
        IReadOnlyList<Expense> expenses = run.Status == PayRunStatus.Draft
            ? service.ApproveAndRecord(data, run)
            : run.Lines.Where(l => l.ExpenseId is { Length: > 0 }).SelectMany(l => data.Expenses.Where(e => e.Id == l.ExpenseId)).ToList();
        if (!data.PayRuns.Contains(run))
            data.PayRuns.Add(run);

        employee.EndDate = lastDay.Date;
        za.Leaving = new ZaLeaving { LastDay = lastDay.Date, Status = status.Trim(), Notes = za.Leaving?.Notes };
        return new ZaFinalPayApproval(data, run, employee, expenses, before, (employee.EndDate, za.Leaving));
    }

    /// <summary>Takes back the last day and leaving a voided final pay recorded, so the employee is paid again and can be given a new final pay.</summary>
    internal static void TakeBackLeaving(CompanyData data, PayRun voided)
    {
        // A final pay is a one-line run with the whole tax period's calculation, paid through the last day and followed by no other pay.
        if (voided.Lines is not [{ Za.Tax.FinalPeriod: true } line]
            || data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is not { Za.Leaving: { } leaving } employee
            || leaving.LastDay.Date > voided.PeriodEnd.Date
            || PaidThrough(data, employee.Id) > voided.PeriodEnd.Date)
            return;

        if (employee.EndDate?.Date == leaving.LastDay.Date)
            employee.EndDate = null;
        employee.Za.Leaving = null;
    }

    /// <summary>The last day of the latest period a standing run paid the employee for, or null when none has.</summary>
    public static DateTime? PaidThrough(CompanyData data, string employeeId) =>
        data.PayRuns
            .Where(r => ZaPayrollService.Stands(r) && r.Lines.Any(l => l.EmployeeId == employeeId && l.Za != null))
            .Select(r => (DateTime?)r.PeriodEnd.Date)
            .Max();

    private static decimal HoursPerDay(Employee employee, ZaEmployee za) =>
        (employee.StandardHoursPerWeek is decimal hours && hours > 0m ? hours : ZaBcea.DeemedHoursPerWeek)
        / (za.DaysPerWeek > 0m ? za.DaysPerWeek : ZaBcea.UsualDaysPerWeek);

    private static int WorkingDays(DateTime from, DateTime to, ZaPayrollRateTable edition)
    {
        IReadOnlyCollection<DateTime> holidays = edition.HolidayDates;
        int days = 0;
        for (DateTime day = from.Date; day <= to.Date; day = day.AddDays(1))
        {
            if (ZaPayDays.IsWorkingDay(day, holidays))
                days++;
        }

        return days;
    }
}
