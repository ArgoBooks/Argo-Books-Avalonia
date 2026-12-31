using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Puts an Irish pay run for one frequency and pay date together on that year's edition, and records or voids it like the Canadian one.</summary>
public class IePayrollService(IIePayrollCalculator? calculator = null, IePayrollRateService? rates = null, IErrorLogger? errorLogger = null)
{
    private readonly PayrollService _canadian = new();

    private IIePayrollCalculator Calculator { get; } = calculator ?? new IePayrollEngine();

    private IePayrollRateService Rates => rates ?? IePayrollRateService.Shared;

    /// <summary>The review notes from the last recalculation: each line's, then the run's own.</summary>
    public IReadOnlyList<IeNote> Notes { get; private set; } = [];

    /// <summary>A draft for the frequency's pay period holding the pay date, with everyone paid on that frequency and employed in it; null when no edition covers the pay date.</summary>
    public PayRun? CreateDraft(CompanyData data, PayFrequency frequency, DateTime payDate, IEnumerable<string>? employeeIds = null) =>
        Draft(data, frequency, payDate, employeeIds, second: false);

    /// <summary>A line with nothing entered: the whole period, and no hours until they are typed for the run.</summary>
    public static PayRunLine NewLine(Employee employee) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
        Ie = new IePayLine { Frequency = employee.PayFrequency },
    };

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;
        if (FrequencyOf(data, run) is not { } frequency)
        {
            Notes = [];
            return;
        }

        DateTime normalPayDay = NormalPayDay(data, frequency, run.PayDate);
        IePayrollRateTable table = Rates.GetForDate(normalPayDay)
                                   ?? throw new IePayrollNotSupportedException(
                                       $"The Irish payroll rates don't cover pay dates in {normalPayDay.Year.ToString(CultureInfo.InvariantCulture)}.");
        try
        {
            Recalculate(data, run, frequency, table);
        }
        catch (Exception ex) when (ex is not IePayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine trips over gives way to the copy built into the app, once that copy is shown to work.
            if (Rates.GetEmbedded(table.EditionId) is not { } embedded || ReferenceEquals(embedded, table))
                throw;

            try
            {
                Recalculate(data, run, frequency, embedded);
            }
            catch
            {
                // The screen shows the built-in copy's error, so the downloaded copy's, which stays in use, is logged before it is lost.
                errorLogger?.LogError(ex, ErrorCategory.Validation, "Payroll.IeEditionFailedOnBothCopies");
                throw;
            }

            Rates.FallBackToEmbedded(table);
        }
    }

    private void Recalculate(CompanyData data, PayRun run, PayFrequency frequency, IePayrollRateTable table)
    {
        IePayrollSetup setup = Setup(data);
        IePayPeriod period = IePeriods.For(frequency, run.PayDate, setup.PayDaysFor(frequency), DateTime.MinValue);
        bool payDayChanged = PayDayChanged(data, frequency, run, setup, period);
        var notes = new List<IeNote>();
        foreach (var line in run.Lines)
        {
            var employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
                continue;

            line.Ie ??= new IePayLine { Frequency = frequency };
            IePayResult result;
            try
            {
                result = Calculator.Calculate(new IePayInput(employee, line, frequency, period.PeriodNumber, run.PayDate, run, table)
                {
                    Setup = setup,
                    EarlierThisYear = EarlierThisYear(data, employee.Id, run),
                    Rpn = RpnFor(employee.Ie, period.TaxYear),
                    Aepn = employee.Ie?.Aepn,
                    PayDayChanged = payDayChanged,
                    EarlierLines = IeDatedLine.For(data.PayRuns.Where(r => r.Id != run.Id), employee.Id),
                });
            }
            catch (IePayrollNotSupportedException ex)
            {
                // Named so the window can say whose pay it can't work out.
                throw new IePayrollNotSupportedException($"{employee.Name} ({ex.Message.TrimEnd('.')})");
            }

            line.Ie = result.Ie;
            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            notes.AddRange(result.Notes);
        }

        Calculator.SettleRun(run, table);
        notes.AddRange(IeEngineNotes.RunNotes(data, run, table));
        Notes = notes;
    }

    /// <summary>The employee's lines from the runs that stand, paid on or before this run's pay date in the same tax year and since the employment's start, which the cumulative tax, USC and LPT go by.</summary>
    public static List<PayRunLine> EarlierThisYear(CompanyData data, string employeeId, PayRun run)
    {
        int taxYear = TaxYearOf(data, run);
        // Someone rejoining this year has a new employment, so pay before the latest start date belongs to the old one.
        DateTime? started = data.Employees.FirstOrDefault(e => e.Id == employeeId)?.StartDate?.Date;
        return data.PayRuns
            .Where(r => r.Id != run.Id && Stands(r) && r.PayDate.Date <= run.PayDate.Date && (started == null || r.PayDate.Date >= started.Value))
            .OrderBy(r => r.PayDate)
            .ThenBy(r => r.ApprovedAt ?? r.CreatedAt)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Ie?.TaxYear == taxYear))
            .ToList();
    }

    /// <summary>Whether a run already stands for the frequency's period holding the pay date, so a new one is a second run for it.</summary>
    public static bool IsSecondRun(CompanyData data, PayFrequency frequency, DateTime payDate)
    {
        if (!IeFrequencies.IsIrish(frequency))
            return false;
        IePayPeriod period = IePeriods.For(frequency, payDate, Setup(data).PayDaysFor(frequency), DateTime.MinValue);
        return data.PayRuns.Any(r => Stands(r) && InPeriod(r, frequency, period.TaxYear, period.PeriodNumber));
    }

    /// <summary>Another run for a period that already has one, such as a bonus or a missed employee's pay: whoever the period already paid gets no basic pay again.</summary>
    public PayRun? CreateSecondRun(CompanyData data, PayFrequency frequency, DateTime payDate, IEnumerable<string>? employeeIds = null) =>
        Draft(data, frequency, payDate, employeeIds, second: true);

    /// <summary>Whether a recorded run stands, rather than being a voided run or the reversal that cancels it.</summary>
    public static bool Stands(PayRun run) => run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    /// <summary>Records each employee's net pay as the Canadian approval does, gives the run its Revenue references, and ends the employment of each leaver it pays a final pay.</summary>
    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run)
    {
        bool wasDraft = run.Status == PayRunStatus.Draft;
        List<Expense> expenses = _canadian.ApproveAndRecord(data, run);
        if (!wasDraft || run.Status != PayRunStatus.Approved)
            return expenses;

        StampReferences(data, run);
        foreach (PayRunLine line in run.Lines.Where(l => l.Ie?.IsFinal == true))
        {
            if (data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId) is { Ie.Leaving: { } leaving } leaver)
            {
                leaver.EndDate = leaving.LastDay.Date;
                leaver.IsArchived = true;
            }
        }

        return expenses;
    }

    /// <summary>Voids an approved run with a reversal whose Irish figures are the run's own negated, or null when the run isn't approved.</summary>
    public PayRun? Void(CompanyData data, PayRun run)
    {
        var reversal = _canadian.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated Irish part of its original.
        for (var i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].Ie is { } ie)
                reversal.Lines[i].Ie = ie.Negated();
        }

        return reversal;
    }

    /// <summary>A one-person final pay draft for the period holding the pay date, with the untaken leave paid out; null without a leaving or when no edition covers the pay date.</summary>
    public PayRun? CreateFinalRun(CompanyData data, Employee employee, DateTime payDate)
    {
        if (employee.Ie?.Leaving is not { } leaving)
            return null;

        PayFrequency frequency = employee.PayFrequency;
        EnsureIrish(frequency);
        if (Rates.GetForDate(NormalPayDay(data, frequency, payDate)) is not { } table)
            return null;

        (DateTime start, DateTime end) = PeriodOf(data, frequency, payDate);
        PayRunLine line = NewLine(employee);
        line.Ie!.IsFinal = true;
        line.Ie.UntakenLeaveDays = UntakenLeaveDays(data, employee, leaving, table);
        if (PaidInPeriod(data, employee.Id, frequency, end))
            line.Ie.DaysPaid = 0m;
        return NewRun(data, payDate, start, end, table, [line]);
    }

    /// <summary>Revenue's payroll run reference: the frequency, the tax year and the period, with R2 and up for a later run in the same period.</summary>
    public static string RunReference(PayFrequency frequency, int taxYear, int periodNumber, int sequence = 1)
    {
        string period = frequency switch
        {
            PayFrequency.Weekly => "WEEKLY-{0}-W{1:00}",
            PayFrequency.Biweekly => "FORTNIGHTLY-{0}-F{1:00}",
            PayFrequency.FourWeekly => "FOURWEEKLY-{0}-P{1:00}",
            _ => "MONTHLY-{0}-M{1:00}",
        };
        string reference = string.Format(CultureInfo.InvariantCulture, period, taxYear, periodNumber);
        return sequence > 1 ? reference + "-R" + sequence.ToString(CultureInfo.InvariantCulture) : reference;
    }

    /// <summary>A payslip's line item id: the run reference, the Employment ID (or the employer reference for someone without a PPSN) and the submission count.</summary>
    public static string LineItemId(string runReference, IeEmployee? employee, int submissionCount = 1)
    {
        string employment = employee == null ? string.Empty
            : IeIds.IsPpsn(employee.Ppsn) || string.IsNullOrWhiteSpace(employee.EmployerReference) ? employee.EmploymentId.Trim() : employee.EmployerReference.Trim();
        return string.Create(CultureInfo.InvariantCulture, $"{runReference}-{employment}-{submissionCount}");
    }

    /// <summary>The first and last day of the frequency's pay period holding the pay date: the week, fortnight or four weeks up to the normal pay day, or the calendar month.</summary>
    public static (DateTime Start, DateTime End) PeriodOf(CompanyData data, PayFrequency frequency, DateTime payDate)
    {
        EnsureIrish(frequency);
        return IeBenefits.PeriodSpan(IePeriods.For(frequency, payDate, Setup(data).PayDaysFor(frequency), DateTime.MinValue));
    }

    /// <summary>The RPN a pay in the tax year goes by: the current one or the one before it for that year, else the current one, which the engine refuses for another year.</summary>
    public static IeRpn? RpnFor(IeEmployee? employee, int taxYear)
    {
        if (employee == null)
            return null;
        if (employee.Rpn?.TaxYear == taxYear)
            return employee.Rpn;
        return employee.PreviousRpn?.TaxYear == taxYear ? employee.PreviousRpn : employee.Rpn;
    }

    private PayRun? Draft(CompanyData data, PayFrequency frequency, DateTime payDate, IEnumerable<string>? employeeIds, bool second)
    {
        EnsureIrish(frequency);
        if (Rates.GetForDate(NormalPayDay(data, frequency, payDate)) is not { } table)
            return null;

        (DateTime start, DateTime end) = PeriodOf(data, frequency, payDate);
        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];
        var lines = new List<PayRunLine>();
        foreach (Employee employee in data.Employees.Where(e => e.Ie != null && e.PayFrequency == frequency && (only == null || only.Contains(e.Id))))
        {
            bool paid = PaidInPeriod(data, employee.Id, frequency, end);
            if (!OnPayroll(employee, start, end, paid, second && only != null))
                continue;

            PayRunLine line = NewLine(employee);
            if (second && paid)
                line.Ie!.DaysPaid = 0m;
            else if (employee.Ie!.Leaving is { } leaving && leaving.LastDay.Date <= end)
            {
                line.Ie!.IsFinal = true;
                line.Ie.UntakenLeaveDays = UntakenLeaveDays(data, employee, leaving, table);
            }

            lines.Add(line);
        }

        return NewRun(data, payDate, start, end, table, lines);
    }

    private PayRun NewRun(CompanyData data, DateTime payDate, DateTime start, DateTime end, IePayrollRateTable table, IEnumerable<PayRunLine> lines)
    {
        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = start,
            PeriodEnd = end,
            RateEditionId = table.EditionId,
            Status = PayRunStatus.Draft,
        };
        run.Lines.AddRange(lines);

        Recalculate(data, run);
        MileagePayback.FillPayRun(data, run);
        return run;
    }

    // Someone archived once their final pay was approved still gets a period they worked in and were never paid for, and a second run named for them.
    private static bool OnPayroll(Employee employee, DateTime start, DateTime end, bool paidInPeriod, bool namedInSecondRun)
    {
        DateTime? lastDay = IeWorkCalendar.LastDay(employee);
        if (employee.StartDate?.Date > end || lastDay < start)
            return false;
        return !employee.IsArchived || (lastDay != null && (namedInSecondRun || !paidInPeriod));
    }

    // The user's figure on the leaving wins; otherwise the leave earned this leave year less what pay runs recorded as taken.
    private static decimal UntakenLeaveDays(CompanyData data, Employee employee, IeLeaving leaving, IePayrollRateTable table)
    {
        if (leaving.UntakenLeaveDays is { } days)
            return days;
        if (leaving.Reason == IeLeavingReason.NeverStarted)
            return 0m;
        return IeLeave.Balance(employee, leaving.LastDay, IeDatedLine.For(data.PayRuns, employee.Id), table.Wages).Untaken;
    }

    private static void StampReferences(CompanyData data, PayRun run)
    {
        if (run.Lines.Select(l => l.Ie).FirstOrDefault(ie => ie != null) is not { } first)
            return;

        // A voided run keeps its reference at Revenue, so the next run for the period takes the next sequence.
        int sequence = 1 + data.PayRuns
            .Where(r => r.Id != run.Id && string.IsNullOrEmpty(r.VoidsPayRunId) && r.Status is PayRunStatus.Approved or PayRunStatus.Void)
            .SelectMany(r => r.Lines)
            .Select(l => l.Ie)
            .OfType<IePayLine>()
            .Where(ie => ie.Frequency == first.Frequency && ie.TaxYear == first.TaxYear && ie.PeriodNumber == first.PeriodNumber)
            .Select(ie => ie.RunSequence)
            .DefaultIfEmpty(0)
            .Max();
        string reference = RunReference(first.Frequency, first.TaxYear, first.PeriodNumber, sequence);
        foreach (PayRunLine line in run.Lines)
        {
            if (line.Ie is not { } ie)
                continue;
            ie.PayrollRunReference = reference;
            ie.RunSequence = sequence;
            ie.SubmissionCount = 1;
            ie.LineItemId = LineItemId(reference, data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId)?.Ie);
        }
    }

    // The normal pay days of earlier runs this year and last are their period ends, so one off the present schedule means the pay day was changed.
    private static bool PayDayChanged(CompanyData data, PayFrequency frequency, PayRun run, IePayrollSetup setup, IePayPeriod period)
    {
        if (frequency == PayFrequency.Monthly)
            return false;
        IePayDays? days = setup.PayDaysFor(frequency);
        DayOfWeek weekday = days?.Weekday ?? run.PayDate.DayOfWeek;
        DateTime cycle = days?.FirstPayDate ?? period.NormalPayDay;
        return data.PayRuns
            .Where(r => r.Id != run.Id && Stands(r) && r.Lines.Any(l => l.Ie?.Frequency == frequency))
            .Select(r => r.PeriodEnd.Date)
            .Where(end => end.Year >= period.TaxYear - 1 && end.Year <= period.TaxYear)
            .Any(end => !IePeriods.PayDays(frequency, end.Year, weekday, cycle).Contains(end));
    }

    private static bool PaidInPeriod(CompanyData data, string employeeId, PayFrequency frequency, DateTime periodEnd) =>
        data.PayRuns.Any(r => Stands(r) && r.PeriodEnd.Date == periodEnd.Date && r.Lines.Any(l => l.EmployeeId == employeeId && l.Ie?.Frequency == frequency));

    private static bool InPeriod(PayRun run, PayFrequency frequency, int taxYear, int periodNumber) =>
        run.Lines.Any(l => l.Ie is { } ie && ie.Frequency == frequency && ie.TaxYear == taxYear && ie.PeriodNumber == periodNumber);

    private static PayFrequency? FrequencyOf(CompanyData data, PayRun run) =>
        run.Lines.Select(l => l.Ie?.Frequency).FirstOrDefault(f => f != null)
        ?? run.Lines.Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)?.PayFrequency).FirstOrDefault(f => f != null);

    private static int TaxYearOf(CompanyData data, PayRun run) =>
        FrequencyOf(data, run) is { } frequency && IeFrequencies.IsIrish(frequency) ? NormalPayDay(data, frequency, run.PayDate).Year : run.PayDate.Year;

    private static DateTime NormalPayDay(CompanyData data, PayFrequency frequency, DateTime payDate) =>
        IePeriods.NormalPayDay(frequency, payDate, Setup(data).PayDaysFor(frequency)?.Weekday ?? payDate.DayOfWeek);

    private static IePayrollSetup Setup(CompanyData data) => data.Settings.Company.IePayroll ?? new IePayrollSetup();

    private static void EnsureIrish(PayFrequency frequency)
    {
        if (!IeFrequencies.IsIrish(frequency))
            throw new IePayrollNotSupportedException($"Irish payroll has no {frequency} pay.");
    }
}
