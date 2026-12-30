using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Puts a Singapore pay run for one wage month together on that year's edition, and records or voids it like the Canadian one.</summary>
public class SgPayrollService(ISgPayrollCalculator? calculator = null, SgPayrollRateService? rates = null, IErrorLogger? errorLogger = null)
{
    private readonly ISgPayrollCalculator _calculator = calculator ?? new SgPayrollEngine();
    private readonly PayrollService _canadian = new();

    private SgPayrollRateService Rates => rates ?? SgPayrollRateService.Shared;

    /// <summary>The review notes from the last recalculation: each line's, then the run's own.</summary>
    public IReadOnlyList<SgNote> Notes { get; private set; } = [];

    /// <summary>A draft for the wage month, the 1st to its last day, with everyone employed in it; null when no edition covers the month.</summary>
    /// <param name="employeeIds">Only these employees, for a run that pays one person.</param>
    public PayRun? CreateDraft(CompanyData data, DateTime wageMonth, DateTime payDate, IEnumerable<string>? employeeIds = null)
    {
        DateTime month = MonthOf(wageMonth);
        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];
        return NewRun(data, month, payDate,
            data.Employees.Where(e => (only == null || only.Contains(e.Id)) && OnPayroll(data, e, month)).Select(NewLine));
    }

    /// <summary>A line with nothing entered: the whole month, and no hours until they are typed for the run.</summary>
    public static PayRunLine NewLine(Employee employee) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = 12,
        Sg = new SgPayLine(),
    };

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

        DateTime month = WageMonthOf(run);
        SgPayrollRateTable table = Rates.GetForDate(month)
                                   ?? throw new SgPayrollNotSupportedException(
                                       $"The Singapore payroll rates don't cover wages for {month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}.");
        try
        {
            Recalculate(data, run, table);
        }
        catch (Exception ex) when (ex is not SgPayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine trips over gives way to the copy built into the app, once that copy is shown to work.
            if (Rates.GetEmbedded(table.EditionId) is not { } embedded || ReferenceEquals(embedded, table))
                throw;

            try
            {
                Recalculate(data, run, embedded);
            }
            catch
            {
                // The screen shows the built-in copy's error, so the downloaded copy's, which stays in use, is logged before it is lost.
                errorLogger?.LogError(ex, ErrorCategory.Validation, "Payroll.SgEditionFailedOnBothCopies");
                throw;
            }

            Rates.FallBackToEmbedded(table);
        }
    }

    private void Recalculate(CompanyData data, PayRun run, SgPayrollRateTable table)
    {
        DateTime month = WageMonthOf(run);
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ?? new SgPayrollSetup();
        List<PayRunLine> earlierThisMonth = EarlierThisWageMonth(data, run);
        var notes = new List<SgNote>();
        foreach (var line in run.Lines)
        {
            var employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
                continue;

            // The hold follows the employee's leaving, so a notice date entered after the draft was made still holds the pay.
            SgPayLine entered = line.Sg ??= new SgPayLine();
            entered.HeldForTaxClearance = employee.Sg is { } sg && SgLeaving.IsHeld(sg, run.PayDate);

            SgPayResult result;
            try
            {
                result = _calculator.Calculate(new SgPayInput(employee, line, run.PayDate, month, table, EarlierThisYear(data, employee.Id, run))
                {
                    Setup = setup,
                    EarlierThisWageMonth = [.. earlierThisMonth.Where(l => l.EmployeeId == employee.Id)],
                });
            }
            catch (SgPayrollNotSupportedException ex)
            {
                // Named so the window can say whose pay it can't work out.
                throw new SgPayrollNotSupportedException($"{employee.Name} ({ex.Message.TrimEnd('.')})");
            }

            line.Sg = result.Sg;
            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            notes.AddRange(result.Notes);
        }

        _calculator.SettleRun(run, earlierThisMonth, table);
        notes.AddRange(SgPayrollEngine.RunNotes(run, earlierThisMonth));
        Notes = notes;
    }

    /// <summary>Every line of the other runs that stand for the same wage month, whose CPF, funds and SDL a second run takes off.</summary>
    public static List<PayRunLine> EarlierThisWageMonth(CompanyData data, PayRun run)
    {
        DateTime month = WageMonthOf(run);
        return data.PayRuns
            .Where(r => r.Id != run.Id && IsSgRun(r) && Stands(r) && WageMonthOf(r) == month)
            .OrderBy(r => r.ApprovedAt ?? r.CreatedAt)
            .SelectMany(r => r.Lines)
            .ToList();
    }

    /// <summary>The employee's lines from the runs that stand for earlier wage months of the same year, which the AW ceiling goes by.</summary>
    public static List<PayRunLine> EarlierThisYear(CompanyData data, string employeeId, PayRun run)
    {
        DateTime month = WageMonthOf(run);
        return data.PayRuns
            .Where(r => r.Id != run.Id && IsSgRun(r) && Stands(r) && WageMonthOf(r).Year == month.Year && WageMonthOf(r) < month)
            .OrderBy(WageMonthOf)
            .ThenBy(r => r.ApprovedAt ?? r.CreatedAt)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId))
            .ToList();
    }

    /// <summary>Whether a run already stands for the wage month, so a new one is another run for it.</summary>
    public static bool IsSecondRun(CompanyData data, DateTime wageMonth)
    {
        DateTime month = MonthOf(wageMonth);
        return data.PayRuns.Any(r => IsSgRun(r) && Stands(r) && WageMonthOf(r) == month);
    }

    /// <summary>Whether a recorded run stands, rather than being a voided run or the reversal that cancels it.</summary>
    public static bool Stands(PayRun run) => run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    /// <summary>The first day of the month a run pays for; a run always covers one whole calendar month.</summary>
    public static DateTime WageMonthOf(PayRun run) => new(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);

    /// <summary>Records each employee's net pay as the Canadian approval does, and ends the employment of someone whose final pay run this is.</summary>
    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run)
    {
        bool wasDraft = run.Status == PayRunStatus.Draft;
        List<Expense> expenses = _canadian.ApproveAndRecord(data, run);
        if (wasDraft && run.Status == PayRunStatus.Approved && FinalRunEmployee(data, run) is { } leaver)
        {
            leaver.EndDate = leaver.Sg!.Leaving!.LastDay.Date;
            leaver.IsArchived = true;
        }

        return expenses;
    }

    public PayRun? Void(CompanyData data, PayRun run)
    {
        var reversal = _canadian.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated Singapore part of its original.
        for (var i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].Sg is { } sg)
                reversal.Lines[i].Sg = Negate(sg);
        }

        return reversal;
    }

    /// <summary>A one-person draft for the month of the last day, dated the final pay day, with the unused leave paid out; null without a leaving, once a final run stands, or when no edition covers the month.</summary>
    public PayRun? CreateFinalRun(CompanyData data, Employee employee, DateTime payDate)
    {
        if (employee.Sg?.Leaving is not { } leaving || FinalRun(data, employee) != null)
            return null;

        PayRunLine line = NewLine(employee);

        // Annual leave is forfeited on dismissal for misconduct, so a dismissed employee's final pay leaves it out.
        if (leaving.Reason != SgLeavingReason.Dismissed)
            line.Sg!.LeaveNotTakenDays = Math.Max(0m, employee.Sg.UnusedLeaveDays);
        return NewRun(data, MonthOf(leaving.LastDay), payDate, [line]);
    }

    /// <summary>The run that stands as the employee's final pay: a run for the month of the last day that pays only them.</summary>
    public static PayRun? FinalRun(CompanyData data, Employee employee) =>
        data.PayRuns.LastOrDefault(r => Stands(r) && r.Lines.Count == 1 && r.Lines[0].EmployeeId == employee.Id && FinalRunEmployee(data, r) != null);

    /// <summary>The default pay date for a wage month: its last working day on the setup's work week, or its last day.</summary>
    public static DateTime DefaultPayDate(SgPayrollSetup setup, DateTime wageMonth, SgPayrollRateTable rates) =>
        setup.PayDay == SgPayDay.LastDay
            ? MonthOf(wageMonth).AddMonths(1).AddDays(-1)
            : SgWorkCalendar.LastWorkingDay(setup.WorkWeek, setup.RestDay, MonthOf(wageMonth), rates.Holidays);

    private PayRun? NewRun(CompanyData data, DateTime month, DateTime payDate, IEnumerable<PayRunLine> lines)
    {
        SgPayrollRateTable? table = Rates.GetForDate(month);
        if (table == null)
            return null;

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = month,
            PeriodEnd = month.AddMonths(1).AddDays(-1),
            RateEditionId = table.EditionId,
            Status = PayRunStatus.Draft,
        };
        run.Lines.AddRange(lines);

        Recalculate(data, run);
        MileagePayback.FillPayRun(data, run);
        return run;
    }

    // Someone archived once their final pay was approved still gets a month they worked in and were never paid for.
    private static bool OnPayroll(CompanyData data, Employee employee, DateTime month)
    {
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        DateTime? lastDay = SgEarnings.LastDay(employee);
        if (employee.StartDate?.Date > monthEnd || lastDay < month)
            return false;
        return !employee.IsArchived
               || (lastDay != null && !data.PayRuns.Any(r => Stands(r) && WageMonthOf(r) == month && r.Lines.Any(l => l.EmployeeId == employee.Id)));
    }

    // A run is a final pay run when it pays one person whose leaving's last day falls in its month.
    private static Employee? FinalRunEmployee(CompanyData data, PayRun run) =>
        run.Lines.Count == 1
        && data.Employees.FirstOrDefault(e => e.Id == run.Lines[0].EmployeeId) is { Sg.Leaving: { } leaving } employee
        && MonthOf(leaving.LastDay) == WageMonthOf(run)
            ? employee
            : null;

    // A company that ran Canadian payroll before Singapore payroll was turned on keeps those runs, which hold no Singapore figures.
    private static bool IsSgRun(PayRun run) => run.Lines.Any(l => l.Sg != null);

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    private static SgPayLine Negate(SgPayLine sg) => new()
    {
        Statutory = [.. sg.Statutory.Select(s => s.Negated())],
        DaysWorked = sg.DaysWorked,
        Hours = -sg.Hours,
        OvertimeHours = -sg.OvertimeHours,
        RestDays = new SgRestDays
        {
            EmployerFull = -sg.RestDays.EmployerFull,
            EmployerHalf = -sg.RestDays.EmployerHalf,
            EmployeeFull = -sg.RestDays.EmployeeFull,
            EmployeeHalf = -sg.RestDays.EmployeeHalf,
        },
        HolidaysWorked = -sg.HolidaysWorked,
        LeaveNotTakenDays = -sg.LeaveNotTakenDays,
        OneOffs = [.. sg.OneOffs.Select(Negate)],
        Deductions = [.. sg.Deductions.Select(d => new SgDeduction { Kind = d.Kind, Name = d.Name, Amount = -d.Amount })],
        HeldForTaxClearance = sg.HeldForTaxClearance,
        WageMonth = sg.WageMonth,
        WorkingDays = sg.WorkingDays,
        HourlyBasic = sg.HourlyBasic,
        DailyBasic = sg.DailyBasic,
        DailyGross = sg.DailyGross,
        Earnings = [.. sg.Earnings.Select(Negate)],
        Ow = -sg.Ow,
        Aw = -sg.Aw,
        OwSubject = -sg.OwSubject,
        AwSubject = -sg.AwSubject,
        CpfTable = sg.CpfTable,
        CpfBand = sg.CpfBand,
        CpfTotal = -sg.CpfTotal,
        CpfEmployee = -sg.CpfEmployee,
        AwTopUp = [.. sg.AwTopUp.Select(t => new SgAwTopUpMonth { Month = t.Month, Total = -t.Total, Employee = -t.Employee })],
        ExcessCpf = -sg.ExcessCpf,
        MbmfMendaki = -sg.MbmfMendaki,
    };

    private static SgEarning Negate(SgEarning earning) => new()
    {
        ItemId = earning.ItemId,
        Name = earning.Name,
        Role = earning.Role,
        Cpf = earning.Cpf,
        Ir8aBox = earning.Ir8aBox,
        Quantity = -earning.Quantity,
        Rate = earning.Rate,
        Amount = -earning.Amount,
    };
}
