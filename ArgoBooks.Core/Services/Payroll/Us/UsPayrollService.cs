using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>Puts a US pay run together from the sample calculator, and records or voids it like the Canadian one.</summary>
public class UsPayrollService(IUsPayrollCalculator? calculator = null, IUsLocalAreaSource? areas = null)
{
    public const string RateEditionId = "US-SAMPLE";

    private const decimal OvertimeMultiplier = 1.5m;

    private readonly IUsPayrollCalculator _calculator = calculator ?? new SampleUsPayrollCalculator();
    private readonly IUsLocalAreaSource _areas = areas ?? new SampleUsLocalAreas();
    private readonly PayrollService _canadian = new();

    public PayRun? CreateDraft(CompanyData data, DateTime payDate, DateTime periodStart, DateTime periodEnd,
        IEnumerable<string>? employeeIds = null)
    {
        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            RateEditionId = RateEditionId,
            Status = PayRunStatus.Draft,
        };

        foreach (var employee in data.Employees.Where(e => !e.IsArchived && (only == null || only.Contains(e.Id))))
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

    /// <summary>Works every line out again from its inputs. Only a draft changes.</summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
            return;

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
            us.SickPay = hourly ? Round(us.SickHours * employee.PayRate) : 0m;
            if (!hourly)
            {
                us.OvertimeHours = 0m;
                us.SickHours = 0m;
            }

            var amounts = new UsPayAmounts(line.BasePay, us.OvertimeHours, us.OvertimePay, us.SickHours, us.SickPay, line.Bonus);
            var result = _calculator.Calculate(employee, amounts, employee.PayFrequency.PeriodsPerYear(),
                data.Settings.Company.UsPayroll, _areas);

            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            us.Taxes = [.. result.Taxes];
            us.Deductions = [.. result.Deductions];
            us.EmployerHsa = result.EmployerHsa;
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

    /// <summary>What the employees have deducted from their pay, taxes and deductions together.</summary>
    public static decimal DeductedFromPay(PayRun run) =>
        run.Lines.Sum(l => l.Us?.DeductedFromPay ?? 0m);

    /// <summary>The employer's own taxes, paid on top of wages.</summary>
    public static decimal EmployerShare(PayRun run) =>
        run.Lines.Sum(l => l.Us?.EmployerShare ?? 0m);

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
        Taxes = us.Taxes.Select(t => new UsTaxLine
        {
            Code = t.Code,
            Name = t.Name,
            AgencyId = t.AgencyId,
            AgencyName = t.AgencyName,
            Employee = -t.Employee,
            Employer = -t.Employer,
            TaxableWages = -t.TaxableWages,
        }).ToList(),
        Deductions = us.Deductions.Select(d => new UsDeductionLine { Kind = d.Kind, Amount = -d.Amount }).ToList(),
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
