using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>What the final settlement window has entered for someone leaving.</summary>
public sealed class IndiaSettlementRequest
{
    public DateTime LastWorkingDay { get; init; }

    public IndiaLeavingReason Reason { get; init; }

    /// <summary>Dismissed for the kind of misconduct that takes away bonus and gratuity.</summary>
    public bool Misconduct { get; init; }

    public decimal NoticePaidDays { get; init; }

    public decimal NoticeShortDays { get; init; }

    public decimal Advances { get; init; }

    /// <summary>Leave the gratuity out, to be paid later from the Bonus and gratuity window.</summary>
    public bool GratuityLater { get; init; }

    /// <summary>The day the window counts as today; a pay-by day already gone pays on it.</summary>
    public DateTime Today { get; init; }
}

/// <summary>A one-person pay run for a final settlement, with each amount it is made of.</summary>
/// <param name="UnpaidMonth">A month before the last one the employee hasn't been paid for, which a pay run must cover first; the run is then null.</param>
/// <param name="SettledBy">The recorded pay run that already settled this employment, which has to be voided before settling again; the run is then null.</param>
/// <param name="PreviousBonus">The bonus for the accounting year before, when it was still owed and this settlement pays it.</param>
/// <param name="Retrenchment">The retrenchment compensation, when the employee is retrenched.</param>
public sealed record IndiaSettlementDraft(
    PayRun? Run,
    IndiaSettlement Settlement,
    IndiaGratuityQuote Gratuity,
    IndiaBonusQuote Bonus,
    decimal LeavePay,
    decimal NoticePay,
    decimal NoticeRecovered,
    decimal Advances,
    DateTime? UnpaidMonth = null,
    PayRun? SettledBy = null,
    IndiaBonusQuote? PreviousBonus = null,
    IndiaRetrenchmentQuote? Retrenchment = null)
{
    public PayRunLine? Line => Run?.Lines.FirstOrDefault();

    /// <summary>Pay for the days worked in the last month, everything earned but the settlement's own amounts.</summary>
    public decimal PayForDays => Line?.India?.Earnings.Where(e => !IndiaFinalSettlement.IsSettlementComponent(e.ComponentId)).Sum(e => e.Amount) ?? 0m;
}

/// <summary>The approved settlement, which can be taken back with everything it changed.</summary>
public sealed class IndiaSettlementApproval
{
    private readonly CompanyData _data;
    private readonly Employee _employee;
    private readonly (DateTime? EndDate, bool Archived, decimal Leave) _before;
    private readonly (DateTime? EndDate, bool Archived, decimal Leave) _after;

    internal IndiaSettlementApproval(CompanyData data, PayRun run, Employee employee, List<Expense> expenses,
        (DateTime? EndDate, bool Archived, decimal Leave) before, (DateTime? EndDate, bool Archived, decimal Leave) after)
    {
        _data = data;
        Run = run;
        _employee = employee;
        Expenses = expenses;
        _before = before;
        _after = after;
    }

    public PayRun Run { get; }

    public List<Expense> Expenses { get; }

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

    private void Set((DateTime? EndDate, bool Archived, decimal Leave) state)
    {
        _employee.EndDate = state.EndDate;
        _employee.IsArchived = state.Archived;
        if (_employee.India is { } india)
            india.UnusedLeaveDays = state.Leave;
    }
}

/// <summary>Works out the full and final settlement of someone leaving as a one-person pay run, and records it.</summary>
public class IndiaFinalSettlement(IndiaPayrollRateService? rates = null, IIndiaPayrollCalculator? calculator = null)
{
    private readonly IndiaPayrollService _payroll = new(calculator, rates);

    private IndiaPayrollRateService Rates => rates ?? IndiaPayrollRateService.Shared;

    public static bool IsSettlementComponent(string componentId) =>
        IndiaSalaryComponent.Leaving().Any(c => string.Equals(c.Id, componentId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The last day of the latest recorded pay period the employee was paid for, or null when none has been.</summary>
    public static DateTime? PaidThrough(CompanyData data, string employeeId) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 }
                        && r.Lines.Any(l => l.EmployeeId == employeeId && l.India != null))
            .Select(r => (DateTime?)r.PeriodEnd.Date)
            .Max();

    /// <summary>The settlement for the request, or null when no edition of the rates covers its pay date.</summary>
    public IndiaSettlementDraft? Draft(CompanyData data, Employee employee, IndiaSettlementRequest request)
    {
        DateTime lastDay = request.LastWorkingDay.Date;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        IndiaLeavingRules rules = (Rates.GetForDate(lastDay) ?? Rates.GetForDate(request.Today.Date))?.Leaving ?? new IndiaLeavingRules();
        DateTime payBy = IndiaLeaving.PayBy(lastDay, request.Reason, setup.WorkingDays, rules);
        DateTime payDate = payBy < request.Today.Date ? request.Today.Date : payBy;
        IndiaPayrollRateTable? table = Rates.GetForDate(payDate);
        if (table == null)
            return null;

        var settlement = new IndiaSettlement
        {
            LastWorkingDay = lastDay,
            Reason = request.Reason,
            Misconduct = request.Misconduct && request.Reason == IndiaLeavingReason.Dismissed,
            PayBy = payBy,
            NoticePaidDays = Math.Max(0m, request.NoticePaidDays),
            NoticeShortDays = Math.Max(0m, request.NoticeShortDays),
            GratuityLater = request.GratuityLater,
        };
        IndiaServiceLength service = employee.StartDate is { } joined ? IndiaLeaving.ServiceBetween(joined, lastDay) : default;
        settlement.ServiceYears = service.Years;
        settlement.ServiceMonths = service.Months;

        DateTime monthStart = new(lastDay.Year, lastDay.Month, 1);
        DateTime? paidThrough = PaidThrough(data, employee.Id);
        IndiaGratuityQuote gratuity = IndiaLeaving.Gratuity(data, employee, table, lastDay, settlement.Reason, settlement.Misconduct);
        settlement.GratuityStatus = gratuity.Status;
        settlement.GratuityNeedsYears = gratuity.MinimumYears;
        var empty = new IndiaBonusQuote(IndiaBonusStatus.Off, IndiaTaxYear.Label(lastDay), 0m, 0m, 0m, 0);

        if (Settled(data, employee) is { } settledBy)
            return new IndiaSettlementDraft(null, settlement, gratuity, empty, 0m, 0m, 0m, 0m, SettledBy: settledBy);

        // A month between the last one paid and the month of leaving would be lost once the employee is archived, so it is paid by a pay run first.
        if (paidThrough is { } through && through < monthStart.AddDays(-1)
            && IndiaLeaving.EmployedOn(employee, through.AddDays(1)) && employee.StartDate?.Date <= monthStart.AddDays(-1))
        {
            return new IndiaSettlementDraft(null, settlement, gratuity, empty, 0m, 0m, 0m, 0m, new DateTime(through.Year, through.Month, 1).AddMonths(1));
        }

        DateTime start = paidThrough is { } paid && paid.AddDays(1) > monthStart ? paid.AddDays(1) : monthStart;
        DateTime end = lastDay;
        if (start > lastDay)
            end = start;

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate,
            PeriodStart = start,
            PeriodEnd = end,
            RateEditionId = table.EditionId,
            Status = PayRunStatus.Draft,
        };
        PayRunLine line = IndiaPayrollService.NewLine(employee);
        run.Lines.Add(line);
        IndiaPayLine india = line.India!;
        india.Settlement = settlement;

        decimal leaveDays = Math.Max(0m, employee.India?.UnusedLeaveDays ?? 0m);

        // Approving clears the leave balance and a void leaves it cleared, so a settlement done again takes the voided one's leave days.
        if (leaveDays == 0m && VoidedSettlement(data, employee) is { LeaveDays: > 0m } voided)
            leaveDays = voided.LeaveDays;

        decimal codeWages = IndiaLeaving.MonthlyCodeWages(employee, setup, table, lastDay);
        decimal gross = IndiaLeaving.MonthlyGross(employee, lastDay);
        decimal leavePay = table.Leaving.LeaveDaysPerMonth > 0m ? IndiaWages.Rupees(codeWages / table.Leaving.LeaveDaysPerMonth * leaveDays) : 0m;
        decimal noticePay = table.Leaving.NoticeDaysPerMonth > 0m ? IndiaWages.Rupees(gross / table.Leaving.NoticeDaysPerMonth * settlement.NoticePaidDays) : 0m;
        decimal noticeRecovered = table.Leaving.NoticeDaysPerMonth > 0m ? IndiaWages.Rupees(gross / table.Leaving.NoticeDaysPerMonth * settlement.NoticeShortDays) : 0m;
        decimal advances = Math.Max(0m, IndiaWages.Rupees(request.Advances));
        settlement.LeaveDays = leavePay > 0m ? leaveDays : 0m;

        if (leavePay > 0m)
            india.OneOffs.Add(OneOff(IndiaSalaryComponent.LeaveNotTakenId, leavePay,
                IndiaLeaving.LeaveTaxFree(employee, setup, table, lastDay, leaveDays, leavePay)));
        if (noticePay > 0m)
            india.OneOffs.Add(OneOff(IndiaSalaryComponent.NoticePayId, noticePay, 0m));

        if (gratuity.IsDue)
        {
            settlement.Gratuity = gratuity.Amount;
            settlement.GratuityYears = gratuity.Years;
            settlement.GratuityPayBy = lastDay.AddDays(table.Leaving.GratuityPayWithinDays);
            if (!request.GratuityLater)
                india.OneOffs.Add(OneOff(IndiaSalaryComponent.GratuityId, gratuity.Amount,
                    IndiaLeaving.GratuityTaxFree(data, employee, table, lastDay, gratuity.Amount)));
        }
        else
        {
            settlement.GratuityLater = false;
        }

        IndiaRetrenchmentQuote? retrenchment = settlement.Reason == IndiaLeavingReason.Retrenched ? IndiaLeaving.Retrenchment(data, employee, table, lastDay) : null;
        if (retrenchment is { IsDue: true })
        {
            settlement.RetrenchmentYears = retrenchment.Years;
            india.OneOffs.Add(OneOff(IndiaSalaryComponent.RetrenchmentId, retrenchment.Amount, IndiaLeaving.RetrenchmentTaxFree(table.Leaving, retrenchment.Amount)));
        }

        var recoveries = new List<IndiaRecovery>();
        if (noticeRecovered > 0m)
            recoveries.Add(new IndiaRecovery { Code = IndiaRecovery.NoticeCode, Name = IndiaRecovery.NoticeName, Amount = noticeRecovered });
        if (advances > 0m)
            recoveries.Add(new IndiaRecovery { Code = IndiaRecovery.AdvanceCode, Name = IndiaRecovery.AdvanceName, Amount = advances });
        india.Recoveries = recoveries.Count > 0 ? recoveries : null;

        IndiaBonusQuote bonus;
        IndiaBonusQuote? previous;
        DateTime? endDate = employee.EndDate;
        employee.EndDate = lastDay;
        try
        {
            // The period's Code wages count towards the bonus, and the bonus itself stays out of Code wages, so one pass gives them.
            _payroll.Recalculate(data, run);
            bonus = IndiaLeaving.Bonus(data, employee, table, lastDay, setup.BonusPercent, settlement.Misconduct, india);
            settlement.BonusStatus = bonus.Status;
            settlement.BonusYear = bonus.Year;

            // Last year's bonus is due within months of the year's end, so someone leaving before it is paid has it settled here with the rest.
            DateTime previousEnd = IndiaTaxYear.Start(lastDay).AddDays(-1);
            previous = employee.StartDate?.Date <= previousEnd && Rates.GetForDate(previousEnd) is { } previousTable
                ? IndiaLeaving.Bonus(data, employee, previousTable, previousEnd, setup.BonusPercent, settlement.Misconduct)
                : null;
            if (previous is { Owed: > 0m })
            {
                india.OneOffs.Add(OneOff(IndiaSalaryComponent.SettlementPreviousBonusId, previous.Owed, 0m));
                settlement.PreviousBonusYear = previous.Year;
            }

            if (bonus.Owed > 0m)
            {
                india.OneOffs.Add(OneOff(IndiaSalaryComponent.SettlementBonusId, bonus.Owed, 0m));
                settlement.BonusWages = bonus.Wages;
            }

            if (bonus.Owed > 0m || previous is { Owed: > 0m })
            {
                settlement.BonusPercent = setup.BonusPercent;
                _payroll.Recalculate(data, run);
            }
        }
        finally
        {
            employee.EndDate = endDate;
        }

        return new IndiaSettlementDraft(run, settlement, gratuity, bonus, leavePay, noticePay, noticeRecovered, advances, PreviousBonus: previous, Retrenchment: retrenchment);
    }

    /// <summary>The recorded pay run that settled the employee's current employment, or null when none stands.</summary>
    public static PayRun? Settled(CompanyData data, Employee employee) =>
        data.PayRuns.LastOrDefault(r => IndiaPayrollService.Stands(r)
                                        && r.Lines.Any(l => l.EmployeeId == employee.Id && ForThisEmployment(l, employee) is { GratuityOnly: false }));

    // The latest settlement of the current employment that was voided, which a settlement done again picks the leave up from.
    private static IndiaSettlement? VoidedSettlement(CompanyData data, Employee employee) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Void && string.IsNullOrEmpty(r.VoidsPayRunId))
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id))
            .Select(l => ForThisEmployment(l, employee))
            .LastOrDefault(s => s is { GratuityOnly: false });

    // A settlement from before a rehire belongs to the earlier employment.
    private static IndiaSettlement? ForThisEmployment(PayRunLine line, Employee employee) =>
        line.India?.Settlement is { } settlement && (employee.StartDate is not { } joined || settlement.LastWorkingDay.Date >= joined.Date) ? settlement : null;

    /// <summary>A one-person pay run that pays only the gratuity a settlement left for later, or null when no edition covers the day.</summary>
    public PayRun? GratuityLater(CompanyData data, Employee employee, PayRunLine settled, DateTime today)
    {
        if (settled.India?.Settlement is not { GratuityLater: true, Gratuity: > 0m } settlement)
            return null;

        DateTime payDate = today.Date;
        IndiaPayrollRateTable? table = Rates.GetForDate(payDate);
        if (table == null)
            return null;

        DateTime day = (PaidThrough(data, employee.Id) ?? settlement.LastWorkingDay).AddDays(1);
        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate,
            PeriodStart = day,
            PeriodEnd = day,
            RateEditionId = table.EditionId,
            Status = PayRunStatus.Draft,
        };
        PayRunLine line = IndiaPayrollService.NewLine(employee);
        line.India!.Settlement = new IndiaSettlement
        {
            LastWorkingDay = settlement.LastWorkingDay,
            Reason = settlement.Reason,
            PayBy = settlement.GratuityPayBy ?? payDate,
            ServiceYears = settlement.ServiceYears,
            ServiceMonths = settlement.ServiceMonths,
            Gratuity = settlement.Gratuity,
            GratuityYears = settlement.GratuityYears,
            GratuityPayBy = settlement.GratuityPayBy,
            GratuityOnly = true,
        };
        line.India.OneOffs.Add(OneOff(IndiaSalaryComponent.GratuityId, settlement.Gratuity,
            IndiaLeaving.GratuityTaxFree(data, employee, table, settlement.LastWorkingDay, settlement.Gratuity)));
        run.Lines.Add(line);

        DateTime? endDate = employee.EndDate;
        employee.EndDate = settlement.LastWorkingDay;
        try
        {
            _payroll.Recalculate(data, run);
        }
        finally
        {
            employee.EndDate = endDate;
        }

        return run;
    }

    /// <summary>The settlement lines whose gratuity was left for later and hasn't been paid since.</summary>
    public static List<(Employee Employee, PayRunLine Line)> GratuityOwed(CompanyData data)
    {
        var lines = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .SelectMany(r => r.Lines)
            .Where(l => l.India?.Settlement != null)
            .ToList();
        return [.. lines
            .Where(l => l.India!.Settlement is { GratuityLater: true, Gratuity: > 0m, GratuityOnly: false })
            .Where(l => !lines.Any(p => p.EmployeeId == l.EmployeeId && p.India!.Settlement!.GratuityOnly))
            .Select(l => (Employee: data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId), Line: l))
            .Where(p => p.Employee != null)
            .Select(p => (p.Employee!, p.Line))];
    }

    /// <summary>The recorded pay run that paid the gratuity a settlement in the run left for later, which has to be voided before the settlement can be.</summary>
    public static PayRun? GratuityPaidLater(CompanyData data, PayRun run)
    {
        if (!IndiaPayrollService.Stands(run))
            return null;
        List<(string EmployeeId, DateTime LastDay)> left = [.. run.Lines
            .Where(l => l.India?.Settlement is { GratuityLater: true, GratuityOnly: false })
            .Select(l => (l.EmployeeId, l.India!.Settlement!.LastWorkingDay.Date))];
        return left.Count == 0 ? null : data.PayRuns.LastOrDefault(r => r != run && IndiaPayrollService.Stands(r)
            && r.Lines.Any(l => l.India?.Settlement is { GratuityOnly: true } paid && left.Contains((l.EmployeeId, paid.LastWorkingDay.Date))));
    }

    /// <summary>Records the settlement's run and expenses, and ends the employee's employment: their last day, archived, and their leave paid out.</summary>
    public IndiaSettlementApproval Approve(CompanyData data, PayRun run, Employee employee)
    {
        IndiaSettlement? settlement = run.Lines.FirstOrDefault()?.India?.Settlement;
        var before = (employee.EndDate, employee.IsArchived, employee.India?.UnusedLeaveDays ?? 0m);
        data.PayRuns.Add(run);
        List<Expense> expenses = _payroll.ApproveAndRecord(data, run);

        if (settlement is { GratuityOnly: false })
        {
            employee.EndDate = settlement.LastWorkingDay;
            employee.IsArchived = true;
            if (employee.India is { } details && settlement.LeaveDays > 0m)
                details.UnusedLeaveDays = 0m;
        }

        var after = (employee.EndDate, employee.IsArchived, employee.India?.UnusedLeaveDays ?? 0m);
        return new IndiaSettlementApproval(data, run, employee, expenses, before, after);
    }

    private static IndiaComponentAmount OneOff(string componentId, decimal amount, decimal taxExempt) =>
        new() { ComponentId = componentId, Amount = amount, TaxExempt = Math.Min(amount, taxExempt) };
}
