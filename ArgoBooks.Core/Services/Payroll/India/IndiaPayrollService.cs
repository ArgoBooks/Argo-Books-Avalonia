using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;
using ArgoBooks.Core.Services.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Puts an Indian pay run together on the edition covering its pay date, and records or voids it like the Canadian one.</summary>
public class IndiaPayrollService(IIndiaPayrollCalculator? calculator = null, IndiaPayrollRateService? rates = null, IErrorLogger? errorLogger = null)
{
    private readonly IIndiaPayrollCalculator _calculator = calculator ?? new IndiaPayrollEngine();
    private readonly PayrollService _canadian = new();

    private IndiaPayrollRateService Rates => rates ?? IndiaPayrollRateService.Shared;

    /// <summary>A draft on the edition covering the pay date, or null when none does, since another tax year's figures would look right and be wrong.</summary>
    public PayRun? CreateDraft(CompanyData data, DateTime payDate, DateTime periodStart, DateTime periodEnd,
        IEnumerable<string>? employeeIds = null)
    {
        IndiaPayrollRateTable? table = Rates.GetForDate(payDate);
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

        foreach (var employee in data.Employees.Where(e => !e.IsArchived && (only == null || only.Contains(e.Id))))
        {
            run.Lines.Add(NewLine(employee));
        }

        Recalculate(data, run);
        MileagePayback.FillPayRun(data, run);
        return run;
    }

    /// <summary>A line for the employee's full month with nothing entered, as a draft starts; salary TDS also works out the months still to come on one.</summary>
    public static PayRunLine NewLine(Employee employee) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        Province = employee.Province,
        PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
        BasePay = employee.GrossPerPeriod(),
        India = new IndiaPayLine(),
    };

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

        IndiaPayrollRateTable payDateTable = Rates.GetForDate(run.PayDate)
                                             ?? throw new IndiaPayrollNotSupportedException(
                                                 $"The Indian payroll tables don't cover a pay date of {run.PayDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");
        IndiaPayrollRateTable table = Rates.GetForDate(run.PeriodEnd)
                                      ?? throw new IndiaPayrollNotSupportedException(
                                          $"The Indian payroll tables don't cover wages for {run.PeriodEnd.ToString("MMMM yyyy", CultureInfo.InvariantCulture)}.");
        try
        {
            Recalculate(data, run, table, payDateTable);
        }
        catch (Exception ex) when (ex is not IndiaPayrollNotSupportedException)
        {
            // A downloaded or cached edition the engine trips over gives way to the copy built into the app, once that copy is shown to work.
            if (Rates.GetEmbedded(table.EditionId) is not { } embedded || ReferenceEquals(embedded, table))
                throw;

            try
            {
                Recalculate(data, run, embedded, payDateTable);
            }
            catch
            {
                // The screen shows the built-in copy's error, so the downloaded copy's, which stays in use, is logged before it is lost.
                errorLogger?.LogError(ex, ErrorCategory.Validation, "Payroll.IndiaEditionFailedOnBothCopies");
                throw;
            }

            Rates.FallBackToEmbedded(table);
        }
    }

    // The wage month's edition sets PF, ESI and the state levies, and the pay date's sets salary TDS, as March's wages paid in April show.
    private void Recalculate(CompanyData data, PayRun run, IndiaPayrollRateTable table, IndiaPayrollRateTable payDateTable)
    {
        IndiaPayrollRateTable? payDateRates = string.Equals(payDateTable.EditionId, table.EditionId, StringComparison.OrdinalIgnoreCase) ? null : payDateTable;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        Dictionary<string, int> staff = IndiaStateLevyRun.StaffByState(data, run.PeriodEnd);
        foreach (var line in run.Lines)
        {
            var employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
                continue;

            var india = line.India ??= new IndiaPayLine();
            IndiaPayResult result;
            try
            {
                result = _calculator.Calculate(new IndiaPayInput(employee, line, run.PayDate, run.PeriodStart, run.PeriodEnd, table,
                    EarlierThisTaxYear(data, employee.Id, run))
                {
                    Setup = setup, StaffByState = staff, PayDateRates = payDateRates, EarlierThisWageYear = EarlierThisWageYear(data, employee.Id, run),
                });
            }
            catch (IndiaPayrollNotSupportedException ex)
            {
                // Named so the window can say whose pay it can't work out.
                throw new IndiaPayrollNotSupportedException($"{employee.Name} ({ex.Message.TrimEnd('.')})");
            }

            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay - india.TotalRecovered;
            india.Statutory = [.. result.Statutory];
            india.EsiCovered = result.Statutory.Any(s => s.Code == IndiaStatutoryCodes.Esi);
            if (result.Wages is { } wages)
            {
                india.WageMonth = wages.WageMonth;
                india.DaysInMonth = wages.DaysInMonth;
                india.DaysPaid = wages.DaysPaid;
                india.Earnings = [.. wages.Earnings];
                india.CodeWages = wages.CodeWages.Wages;
                india.LeftOut = wages.CodeWages.LeftOut;
                india.AddedBack = wages.CodeWages.AddedBack;
            }

            IndiaStateLevyRun.AddCatchUp(data, run, line, employee, table, setup);
        }

        List<PayRunLine> earlierThisMonth = EarlierThisWageMonth(data, run);
        IndiaStateLevyRun.AddTopUps(run, earlierThisMonth, table);
        _calculator.SettleRun(run, earlierThisMonth, table);
    }

    /// <summary>Every line of the other recorded runs for the same wage month as this run, the month its period ends in.</summary>
    public static List<PayRunLine> EarlierThisWageMonth(CompanyData data, PayRun run) =>
        data.PayRuns
            .Where(r => r.Id != run.Id && r.Status != PayRunStatus.Draft
                        && r.PeriodEnd.Year == run.PeriodEnd.Year && r.PeriodEnd.Month == run.PeriodEnd.Month)
            .SelectMany(r => r.Lines)
            .ToList();

    /// <summary>The employee's lines from the other recorded runs paid in the same tax year on or before this run's pay date.</summary>
    public static List<PayRunLine> EarlierThisTaxYear(CompanyData data, string employeeId, PayRun run)
    {
        DateTime from = IndiaTaxYear.Start(run.PayDate);
        return data.PayRuns
            .Where(r => r.Id != run.Id && r.Status != PayRunStatus.Draft
                        && r.PayDate.Date >= from && r.PayDate.Date <= run.PayDate.Date)
            .OrderBy(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId))
            .ToList();
    }

    /// <summary>The employee's lines from the other runs that stand for the wage month's tax year up to the wage month, so a voided run gives no ESI cover.</summary>
    public static List<PayRunLine> EarlierThisWageYear(CompanyData data, string employeeId, PayRun run)
    {
        DateTime month = new(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);
        DateTime from = IndiaTaxYear.Start(month);
        return data.PayRuns
            .Where(r => r.Id != run.Id && Stands(r))
            .OrderBy(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && WageMonthOf(l, r) >= from && WageMonthOf(l, r) <= month))
            .ToList();
    }

    /// <summary>Whether a recorded run stands, rather than being a voided run or the reversal that cancels it.</summary>
    public static bool Stands(PayRun run) => run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    private static DateTime WageMonthOf(PayRunLine line, PayRun run) =>
        line.India is { WageMonth.Year: > 1 } india ? new DateTime(india.WageMonth.Year, india.WageMonth.Month, 1) : new DateTime(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);

    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run) => _canadian.ApproveAndRecord(data, run);

    public PayRun? Void(CompanyData data, PayRun run)
    {
        // Settling again after this void would pay a gratuity that a later run has already paid.
        if (IndiaFinalSettlement.GratuityPaidLater(data, run) != null)
            return null;

        var reversal = _canadian.Void(data, run);
        if (reversal == null)
            return null;

        // The reversal copies the lines in order, so each one takes the negated Indian part of its original.
        for (var i = 0; i < run.Lines.Count; i++)
        {
            if (run.Lines[i].India is { } india)
                reversal.Lines[i].India = Negate(india);
        }

        return reversal;
    }

    private static IndiaPayLine Negate(IndiaPayLine india) => new()
    {
        Statutory = india.Statutory.Select(s => new IndiaStatutoryLine
        {
            Code = s.Code,
            Name = s.Name,
            AgencyId = s.AgencyId,
            AgencyName = s.AgencyName,
            Employee = -s.Employee,
            Employer = -s.Employer,
            Wages = -s.Wages,
            CatchUpEmployee = -s.CatchUpEmployee,
            CatchUpEmployer = -s.CatchUpEmployer,
            TopUp = -s.TopUp,
        }).ToList(),
        DaysWithoutPay = india.DaysWithoutPay,
        OvertimeHours = india.OvertimeHours,
        OneOffs = india.OneOffs.Select(o => new IndiaComponentAmount { ComponentId = o.ComponentId, Amount = -o.Amount, TaxExempt = -o.TaxExempt }).ToList(),
        WageMonth = india.WageMonth,
        DaysInMonth = india.DaysInMonth,
        DaysPaid = india.DaysPaid,
        Earnings = india.Earnings.Select(e => new IndiaEarning
        {
            ComponentId = e.ComponentId,
            Name = e.Name,
            CodeWages = e.CodeWages,
            Taxable = e.Taxable,
            PaidAs = e.PaidAs,
            MonthlyRate = e.MonthlyRate,
            Amount = -e.Amount,
            TaxExempt = -e.TaxExempt,
        }).ToList(),
        CodeWages = -india.CodeWages,
        LeftOut = -india.LeftOut,
        AddedBack = -india.AddedBack,
        EsiCovered = india.EsiCovered,
        Settlement = india.Settlement,
        BonusYear = india.BonusYear,
        Recoveries = india.Recoveries?.Select(r => new IndiaRecovery { Code = r.Code, Name = r.Name, Amount = -r.Amount }).ToList(),
    };
}
