using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Puts a US pay run together on the edition covering its pay date, and records or voids it like the Canadian one.</summary>
public class UsPayrollService(IUsPayrollCalculator? calculator = null, UsPayrollRateService? rates = null, IErrorLogger? errorLogger = null)
{
    private const decimal OvertimeMultiplier = 1.5m;

    private readonly IUsPayrollCalculator _calculator = calculator ?? new UsPayrollEngine();
    private readonly PayrollService _canadian = new();

    private UsPayrollRateService Rates => rates ?? UsPayrollRateService.Shared;

    /// <summary>A draft on the edition covering the pay date, or null when none does, since another edition's figures would look right and be wrong.</summary>
    public PayRun? CreateDraft(CompanyData data, DateTime payDate, DateTime periodStart, DateTime periodEnd,
        IEnumerable<string>? employeeIds = null)
    {
        UsPayrollRateTable? table = Rates.GetForDate(payDate);
        if (table == null)
            return null;

        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            RateEditionId = table.EditionId,
            Status = PayRunStatus.Draft,
        };

        foreach (var employee in Paid(data, only))
        {
            run.Lines.Add(new PayRunLine
            {
                EmployeeId = employee.Id,
                EmployeeName = employee.Name,
                Province = employee.Province,
                PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
                BasePay = employee.GrossPerPeriod(),
                Us = new UsPayLine(),
            });
        }

        Recalculate(data, run);
        MileagePayback.FillPayRun(data, run);
        return run;
    }

    /// <summary>Each employee whose pay the edition can't work out, and why: a work state or area to fix on the employee, a state the tables lack, or what the app can't calculate yet.</summary>
    public IReadOnlyList<UsPayRefusal> Unsupported(CompanyData data, DateTime payDate, IEnumerable<string>? employeeIds = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        // With no edition at all the whole run is refused by CreateDraft, so nobody is singled out here.
        UsPayrollRateTable? table = Rates.GetForDate(payDate);
        if (table == null)
            return [];

        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];
        try
        {
            return Unsupported(data, payDate, only, table);
        }
        catch (Exception ex) when (ex is not UsPayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine trips over gives way to the copy built into the app, once that copy is shown to work.
            if (Rates.GetEmbedded(table.EditionId) is not { } embedded || ReferenceEquals(embedded, table))
                throw;

            List<UsPayRefusal> unsupported = OnBuiltInCopy(ex, () => Unsupported(data, payDate, only, embedded));
            Rates.FallBackToEmbedded(table);
            return unsupported;
        }
    }

    private List<UsPayRefusal> Unsupported(CompanyData data, DateTime payDate, HashSet<string>? only, UsPayrollRateTable table)
    {
        int employeeCount = ActiveEmployees(data);
        var unsupported = new List<UsPayRefusal>();

        foreach (var employee in Paid(data, only))
        {
            if (Reason(data, employee, payDate, table, employeeCount) is { } reason)
                unsupported.Add(new UsPayRefusal(employee.Name, reason.Kind, reason.Detail));
        }

        return unsupported;
    }

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

        UsPayrollRateTable table = Rates.GetForDate(run.PayDate)
                                   ?? throw new UsPayrollNotSupportedException(
                                       $"The US payroll tables don't cover a pay date of {run.PayDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");
        try
        {
            Recalculate(data, run, table);
        }
        catch (Exception ex) when (ex is not UsPayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine trips over gives way to the copy built into the app, once that copy is shown to work.
            if (Rates.GetEmbedded(table.EditionId) is not { } embedded || ReferenceEquals(embedded, table))
                throw;

            OnBuiltInCopy(ex, () => { Recalculate(data, run, embedded); return run; });
            Rates.FallBackToEmbedded(table);
        }
    }

    // The screen shows the built-in copy's error, so the error from the downloaded copy, which stays in use, is logged before it is lost.
    private T OnBuiltInCopy<T>(Exception downloadedCopyError, Func<T> retry)
    {
        try
        {
            return retry();
        }
        catch
        {
            errorLogger?.LogError(downloadedCopyError, ErrorCategory.Validation, "Payroll.UsEditionFailedOnBothCopies");
            throw;
        }
    }

    private void Recalculate(CompanyData data, PayRun run, UsPayrollRateTable table)
    {
        int employeeCount = ActiveEmployees(data);

        foreach (var line in run.Lines)
        {
            var employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
                continue;

            var us = line.Us ??= new UsPayLine();
            var hourly = employee.PayType == PayType.Hourly;

            // An hourly employee's regular pay is stored too, so the stub's earnings add up to gross.
            if (hourly)
                line.BasePay = Round(line.HoursWorked * employee.PayRate);

            us.OvertimePay = hourly ? Round(us.OvertimeHours * employee.PayRate * OvertimeMultiplier) : 0m;
            if (!hourly)
                us.OvertimeHours = 0m;

            // A salaried employee's sick hours only come off their balance, since their pay is the same either way.
            us.SickPay = hourly ? Round(us.SickHours * employee.PayRate) : 0m;

            var amounts = new UsPayAmounts(line.BasePay, us.OvertimeHours, us.OvertimePay, us.SickHours, us.SickPay, line.Bonus,
                us.CardTips, us.CashTips);
            UsPayResult result;
            try
            {
                result = _calculator.Calculate(Input(data, employee, amounts, run.PayDate, table, run, employeeCount));
            }
            catch (UsPayrollNotSupportedException ex)
            {
                // Named the way Unsupported names people, so the window can say whose pay it can't work out.
                throw new UsPayrollNotSupportedException($"{employee.Name} ({ex.Message.TrimEnd('.')})");
            }

            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            us.Taxes = [.. result.Taxes];
            us.Deductions = [.. result.Deductions];
            us.EmployerHsa = result.EmployerHsa;
            us.FederalRegularWithholding = result.FederalRegularWithholding;
            us.TaxedCardTips = result.TaxedCardTips;
            us.TaxedCashTips = result.TaxedCashTips;
            us.SickHoursEarned = result.SickHoursEarned;
            us.SickBalanceAfter = SickBalanceAfter(data, employee, run, us);
        }
    }

    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run) => _canadian.ApproveAndRecord(data, run);

    public PayRun? Void(CompanyData data, PayRun run)
    {
        var reversal = _canadian.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated US part of its original.
        for (var i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].Us is { } us)
                reversal.Lines[i].Us = Negate(us);
        }

        return reversal;
    }

    private static IEnumerable<Employee> Paid(CompanyData data, HashSet<string>? only) =>
        data.Employees.Where(e => !e.IsArchived && (only == null || only.Contains(e.Id)));

    /// <summary>The company's employee count that small-employer rules go by: everyone not archived.</summary>
    public static int ActiveEmployees(CompanyData data) => data.Employees.Count(e => !e.IsArchived);

    private static UsPayInput Input(CompanyData data, Employee employee, UsPayAmounts amounts, DateTime payDate,
        UsPayrollRateTable table, PayRun? run, int employeeCount) =>
        new(employee, amounts, payDate, employee.PayFrequency.PeriodsPerYear(), data.Settings.Company.UsPayroll, table,
            UsYearToDate.For(data, employee, payDate, run, table), employeeCount, PriorYearSocialSecurityWages(data, employee, payDate, table),
            run == null ? null : PeriodRegularPay(data, employee, run));

    // The pre-tax catch-up depends on last year's Social Security wages from this company.
    private static decimal PriorYearSocialSecurityWages(CompanyData data, Employee employee, DateTime payDate, UsPayrollRateTable table) =>
        UsYearToDate.For(data, employee, new DateTime(payDate.Year - 1, 12, 31), null, table).WagesFor(UsTaxCodes.SocialSecurity);

    /// <summary>The employee's latest approved regular pay for the run's period or the period before, paid in the run's calendar year, which Publication 15 adds a bonus on its own check to.</summary>
    private static UsRegularPay? PeriodRegularPay(CompanyData data, Employee employee, PayRun run)
    {
        DateTime from = PrecedingPeriodStart(run.PeriodStart.Date, employee.PayFrequency);
        PayRunLine? line = data.PayRuns
            .Where(r => r.Id != run.Id && r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId)
                        && r.PayDate.Year == run.PayDate.Year
                        && r.PeriodStart.Date <= run.PeriodEnd.Date && r.PeriodEnd.Date >= from)
            .OrderByDescending(r => r.PeriodEnd).ThenByDescending(r => r.PayDate)
            .SelectMany(r => r.Lines)
            .FirstOrDefault(l => l.EmployeeId == employee.Id && l.Us != null && l.GrossPay - l.Bonus > 0m);
        if (line == null)
            return null;

        // A line keeps only its totals, and the engine takes deductions off regular wages before the bonus.
        decimal federal = line.Us!.Taxes.Where(t => t.Code == UsTaxCodes.Federal).Sum(t => t.TaxableWages);
        Dictionary<string, decimal> states = line.Us.Taxes
            .Where(t => t.Code.StartsWith(UsTaxCodes.State(string.Empty), StringComparison.Ordinal))
            .GroupBy(t => t.Code[UsTaxCodes.State(string.Empty).Length..])
            .ToDictionary(g => g.Key, g => Math.Max(0m, g.Sum(t => t.TaxableWages) - line.Bonus));
        return new UsRegularPay(Math.Max(0m, federal - line.Bonus), line.Us.FederalRegularWithholding, states);
    }

    // The lengths match the default periods the pay run window offers for each frequency.
    private static DateTime PrecedingPeriodStart(DateTime periodStart, PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => periodStart.AddDays(-7),
        PayFrequency.SemiMonthly => periodStart.AddDays(-15),
        PayFrequency.Monthly => periodStart.AddMonths(-1),
        PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
        _ => periodStart.AddDays(-14),
    };

    /// <summary>Why the employee's pay can't be worked out, worded to follow their name, or null when it can.</summary>
    private (UsPayRefusalKind Kind, string Detail)? Reason(CompanyData data, Employee employee, DateTime payDate, UsPayrollRateTable table,
        int employeeCount)
    {
        if (string.IsNullOrWhiteSpace(employee.Province))
            return (UsPayRefusalKind.NoWorkState, string.Empty);

        string work = UsTaxCodes.Normalize(employee.Province);
        if (table.StateFor(work, payDate) == null)
        {
            // UsStates gives back the code itself for anything that isn't one of the 50 states or DC.
            string name = UsStates.Name(work);
            return name == work ? (UsPayRefusalKind.NotAUsState, work) : (UsPayRefusalKind.StateNotInTables, name);
        }

        UsEmployee us = employee.Us ?? new UsEmployee();
        foreach (string id in us.HomeLocalAreaIds.Concat(us.WorkLocalAreaIds).Where(i => !string.IsNullOrWhiteSpace(i)))
        {
            UsLocalAreaRates? area = table.Area(id);
            if (area is not { Retired: false })
                return (UsPayRefusalKind.AreaChanged, area?.Name.Trim() ?? string.Empty);
        }

        // The engine applies every other rule, so a trial pay at their usual gross finds what it would refuse.
        try
        {
            var amounts = new UsPayAmounts(employee.GrossPerPeriod(), 0m, 0m, 0m, 0m, 0m);
            _calculator.Calculate(Input(data, employee, amounts, payDate, table, null, employeeCount));
            return null;
        }
        catch (UsPayrollNotSupportedException ex)
        {
            return (UsPayRefusalKind.CantWorkOut, ex.Message.TrimEnd('.'));
        }
    }

    private static decimal SickBalanceAfter(CompanyData data, Employee employee, PayRun run, UsPayLine us)
    {
        var sick = employee.Us?.SickLeave;
        if (sick == null)
            return 0m;

        // The cap applies after every run, so a balance that hit it earlier starts the next run at the cap.
        var balance = sick.OpeningBalance;
        var earlier = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 }
                        && r.Id != run.Id && r.PayDate <= run.PayDate)
            .OrderBy(r => r.PayDate);
        foreach (var l in earlier.SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.Us != null)))
            balance = Capped(balance + l.Us!.SickHoursEarned - l.Us.SickHours, sick);

        return Capped(balance + us.SickHoursEarned - us.SickHours, sick);
    }

    private static decimal Capped(decimal balance, UsSickLeave sick)
    {
        var floored = Math.Max(0m, balance);
        return sick.Cap.HasValue ? Math.Min(floored, sick.Cap.Value) : floored;
    }

    private static UsPayLine Negate(UsPayLine us) => new()
    {
        OvertimeHours = -us.OvertimeHours,
        OvertimePay = -us.OvertimePay,
        SickHours = -us.SickHours,
        SickPay = -us.SickPay,
        SickHoursEarned = -us.SickHoursEarned,
        SickBalanceAfter = 0m,
        EmployerHsa = -us.EmployerHsa,
        FederalRegularWithholding = -us.FederalRegularWithholding,
        CardTips = -us.CardTips,
        CashTips = -us.CashTips,
        TaxedCardTips = -us.TaxedCardTips,
        TaxedCashTips = -us.TaxedCashTips,
        Taxes = us.Taxes.Select(t => new UsTaxLine
        {
            Code = t.Code,
            Name = t.Name,
            AgencyId = t.AgencyId,
            AgencyName = t.AgencyName,
            Employee = -t.Employee,
            Employer = -t.Employer,
            TaxableWages = -t.TaxableWages,
            TipWages = -t.TipWages,
            TipShortfall = -t.TipShortfall,
            CollectedForEarlier = -t.CollectedForEarlier,
            WrittenOff = -t.WrittenOff,
            Uncollected = -t.Uncollected,
        }).ToList(),
        Deductions = us.Deductions.Select(d => new UsDeductionLine { Kind = d.Kind, Amount = -d.Amount }).ToList(),
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
