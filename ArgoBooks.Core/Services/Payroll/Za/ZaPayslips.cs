using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One earnings row of a payslip, with the hours and the rate an hour when the amount was worked out from them.</summary>
public sealed record ZaPayslipEarning(string Name, decimal Hours, decimal Rate, decimal Amount);

/// <summary>A named amount on a payslip, such as a deduction or what the employer paid; the name is English and is translated when printed.</summary>
public sealed record ZaPayslipAmount(string Name, decimal Amount);

/// <summary>Everything a South African payslip prints, which section 33 of the Basic Conditions of Employment Act asks for.</summary>
/// <param name="KilometrePay">Kilometre pay paid with the wages, outside gross pay.</param>
/// <param name="OrdinaryRate">The ordinary pay for an hour, a salary turned into an hourly rate as section 35 of the Act does.</param>
/// <param name="LeaveBalance">Days of annual leave unused after this pay.</param>
/// <param name="YearGross">Gross pay in the tax year up to this pay, this one included.</param>
public sealed record ZaPayslip(
    string EmployerName,
    string EmployerAddress,
    string EmployeeName,
    string JobTitle,
    string EmployeeNumber,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    DateTime PayDate,
    IReadOnlyList<ZaPayslipEarning> Earnings,
    decimal GrossPay,
    IReadOnlyList<ZaPayslipAmount> Deductions,
    decimal NetPay,
    decimal KilometrePay,
    decimal OrdinaryRate,
    decimal OvertimeRate,
    decimal OrdinaryHours,
    decimal OvertimeHours,
    decimal SundayHours,
    decimal HolidayHours,
    IReadOnlyList<ZaPayslipAmount> EmployerContributions,
    IReadOnlyList<ZaPayslipAmount> TaxableBenefits,
    decimal LeaveBalance,
    decimal YearGross,
    decimal YearPaye,
    decimal YearUif,
    string RateEdition)
{
    public decimal TotalDeductions => Deductions.Sum(d => d.Amount);
}

/// <summary>Puts a South African payslip together from a pay run line's stored figures, so a reprint matches what the employee was given.</summary>
public static class ZaPayslips
{
    public const string OrdinaryHours = "Ordinary hours";
    public const string OvertimeHours = "Overtime hours";
    public const string SundayHours = "Sunday hours";
    public const string HolidayHours = "Public holiday hours";
    public const string PayeDeduction = "PAYE (income tax)";
    public const string UifDeduction = "UIF (unemployment insurance)";

    // Section 10 of the Act sets overtime at one and a half times, the rate shown when the line's rates edition can't be found.
    private const decimal ActOvertime = 1.5m;

    public static ZaPayslip For(CompanyData data, PayRun run, PayRunLine line)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        ZaPayLine za = line.Za ?? new ZaPayLine();

        var earnings = za.Items.Where(i => i.InGross)
            .Select(i => new ZaPayslipEarning(EarningName(i), i.Hours, i.Rate, i.Amount))
            .ToList();
        var deductions = za.Statutory.Where(s => s.Employee != 0m)
            .Select(s => new ZaPayslipAmount(DeductionName(s), s.Employee))
            .Concat(za.Recoveries.Where(r => r.Amount != 0m).Select(r => new ZaPayslipAmount(r.Name, r.Amount)))
            .ToList();

        // The Employment Tax Incentive is the employer's own relief and never goes on the employee's payslip.
        var employer = za.Statutory.Where(s => s.Employer > 0m && s.Code != ZaStatutoryCodes.Eti)
            .Select(s => new ZaPayslipAmount(ShortName(s), s.Employer))
            .ToList();
        var benefits = za.Items.Where(i => !i.InGross && i.Kind is not (ZaPayItemKind.KilometrePay or ZaPayItemKind.KilometrePayTaxed))
            .Select(i => new ZaPayslipAmount(BenefitName(i), i.Amount))
            .ToList();

        List<PayRunLine> year = [.. EarlierThisTaxYear(data, line.EmployeeId, run), line];
        ZaBeforeArgo? before = employee?.Za?.BeforeArgo is { } typed && typed.TaxYear == ZaTaxYear.For(run.PayDate) ? typed : null;

        decimal ordinaryRate = OrdinaryRate(employee, run, za);
        decimal multiple = Edition(run)?.Bcea.Overtime ?? 0m;
        decimal overtimeRate = za.Items.FirstOrDefault(i => i.Kind == ZaPayItemKind.Overtime && i.Rate > 0m)?.Rate
                               ?? Cents(ordinaryRate * (multiple > 0m ? multiple : ActOvertime));

        return new ZaPayslip(
            data.Settings.Company.Name,
            AddressLine(data.Settings.Company),
            line.EmployeeName.Length > 0 ? line.EmployeeName : employee?.Name ?? string.Empty,
            employee?.Za?.JobTitle ?? string.Empty,
            employee?.EmployeeNumber ?? string.Empty,
            run.PeriodStart,
            run.PeriodEnd,
            run.PayDate,
            earnings,
            line.GrossPay,
            deductions,
            line.NetPay,
            line.Mileage,
            ordinaryRate,
            overtimeRate,
            za.OrdinaryHours,
            za.OvertimeHours,
            za.SundayHours,
            za.HolidayHours,
            employer,
            benefits,
            employee == null ? 0m : LeaveBalance(data, employee, run, line),
            year.Sum(l => l.GrossPay) + (before == null ? 0m : CashIncome(before)),
            year.Sum(l => EmployeeAmount(l, ZaStatutoryCodes.Paye)) + (before?.Paye ?? 0m),
            year.Sum(l => EmployeeAmount(l, ZaStatutoryCodes.Uif)) + (before?.UifEmployee ?? 0m),
            run.RateEditionId);
    }

    /// <summary>The business's address on one line as South African letters write it, such as "14 Kloof Street, Gardens, Cape Town 8001".</summary>
    public static string AddressLine(CompanyInfo company) =>
        string.Join(", ", new[]
        {
            company.Address?.Trim(),
            string.Join(" ", new[] { company.City?.Trim(), company.PostalCode?.Trim() }.Where(p => !string.IsNullOrEmpty(p))),
        }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>The short English name of a statutory line, such as "UIF" or "Pension fund", whatever name the line was stored with.</summary>
    public static string ShortName(PayrollStatutoryLine line) => line.Code switch
    {
        ZaStatutoryCodes.Paye => ZaStatutoryCodes.PayeName,
        ZaStatutoryCodes.Uif => ZaStatutoryCodes.UifName,
        ZaStatutoryCodes.Sdl => ZaStatutoryCodes.SdlName,
        ZaStatutoryCodes.Pension => ZaStatutoryCodes.PensionName,
        ZaStatutoryCodes.Provident => ZaStatutoryCodes.ProvidentName,
        ZaStatutoryCodes.Annuity => ZaStatutoryCodes.AnnuityName,
        ZaStatutoryCodes.Medical => ZaStatutoryCodes.MedicalName,
        ZaStatutoryCodes.Union => ZaStatutoryCodes.UnionName,
        _ => line.Name,
    };

    /// <summary>The employee's pay rate in force on the day: the newest pay change dated on or before it.</summary>
    internal static decimal RateOn(Employee employee, DateTime day) =>
        employee.Za?.PayChanges.Where(c => c.From.Date <= day.Date).MaxBy(c => c.From)?.Rate ?? employee.PayRate;

    internal static string Date(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Money(decimal amount) => MoneyFormat.Number(amount, "ZAR");

    internal static string Rand(decimal amount) => MoneyFormat.Format(amount, "ZAR", "R", 2);

    internal static string Hours(decimal hours) => hours.ToString("N2", CultureInfo.InvariantCulture);

    // A row of hours is named for the hours, as section 33 asks, and every other row keeps the English name the pay engine stored.
    private static string EarningName(ZaPayItem item) => item.Kind switch
    {
        ZaPayItemKind.Wages => OrdinaryHours,
        ZaPayItemKind.Overtime => OvertimeHours,
        ZaPayItemKind.Sunday => SundayHours,
        ZaPayItemKind.PublicHoliday => HolidayHours,
        _ => item.Name,
    };

    private static string DeductionName(PayrollStatutoryLine line) => line.Code switch
    {
        ZaStatutoryCodes.Paye => PayeDeduction,
        ZaStatutoryCodes.Uif => UifDeduction,
        _ => ShortName(line),
    };

    private static string BenefitName(ZaPayItem item) => item.Code switch
    {
        ZaIrp5Codes.PensionBenefit => ZaStatutoryCodes.PensionName,
        ZaIrp5Codes.ProvidentBenefit => ZaStatutoryCodes.ProvidentName,
        ZaIrp5Codes.AnnuityBenefit => ZaStatutoryCodes.AnnuityName,
        ZaIrp5Codes.MedicalBenefit => ZaStatutoryCodes.MedicalName,
        ZaIrp5Codes.CouncilBenefit => ZaStatutoryCodes.UnionName,
        ZaIrp5Codes.FringeBenefit => ZaPayItemNames.LoanBenefit,
        ZaIrp5Codes.CarBenefit => ZaPayItemNames.CarBenefit,
        _ => item.Name,
    };

    private static decimal OrdinaryRate(Employee? employee, PayRun run, ZaPayLine za)
    {
        if (za.Items.FirstOrDefault(i => i.Kind == ZaPayItemKind.Wages && i.Rate > 0m) is { } wages)
        {
            return wages.Rate;
        }

        if (employee == null)
        {
            return 0m;
        }

        decimal rate = RateOn(employee, run.PeriodStart);
        if (employee.PayType == PayType.Hourly)
        {
            return rate;
        }

        // The same hourly rate the pay engine worked overtime from: the period's salary over the usual week.
        decimal hours = employee.StandardHoursPerWeek ?? 0m;
        int periods = za.PeriodsInYear > 0 ? za.PeriodsInYear : employee.PayFrequency switch { PayFrequency.Weekly => 52, PayFrequency.Biweekly => 26, PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly), _ => 12 };
        decimal periodSalary = Cents(rate / periods);
        return Cents(periods switch
        {
            52 => ZaBcea.HourlyRateWeekly(periodSalary, hours),
            26 => ZaBcea.HourlyRateWeekly(periodSalary / 2m, hours),
            _ => ZaBcea.HourlyRate(periodSalary, hours),
        });
    }

    private static ZaPayrollRateTable? Edition(PayRun run) =>
        (string.IsNullOrEmpty(run.RateEditionId) ? null : ZaPayrollRateService.Shared.GetEdition(run.RateEditionId))
        ?? ZaPayrollRateService.Shared.GetForDate(run.PayDate);

    /// <summary>The employee's lines from the other runs that still stand in the pay date's tax year up to the pay date.</summary>
    private static IEnumerable<PayRunLine> EarlierThisTaxYear(CompanyData data, string employeeId, PayRun run)
    {
        DateTime from = ZaTaxYear.Start(ZaTaxYear.For(run.PayDate));
        return data.PayRuns
            .Where(r => r.Id != run.Id && ZaPayrollService.Stands(r) && r.PayDate.Date >= from && r.PayDate.Date <= run.PayDate.Date)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Za != null));
    }

    private static decimal LeaveBalance(CompanyData data, Employee employee, PayRun run, PayRunLine line)
    {
        DateTime from = employee.Za?.LeaveStartDate?.Date ?? DateTime.MinValue;
        IEnumerable<PayRunLine> recorded = data.PayRuns
            .Where(r => r.Id != run.Id && r.Status != PayRunStatus.Draft && r.PayDate.Date >= from && r.PayDate.Date <= run.PayDate.Date)
            .SelectMany(r => r.Lines);
        return ZaLeave.Balance(employee, [.. recorded, line], run.PayDate);
    }

    // Pay before Argo Books is typed by IRP5 code, so the cash part of it is the salary, allowance and other income codes, kilometre pay and the totals left out.
    private static decimal CashIncome(ZaBeforeArgo before) =>
        before.ByCode
            .Where(c => c.Key.Length == 4 && (c.Key.StartsWith("36", StringComparison.Ordinal) || c.Key.StartsWith("37", StringComparison.Ordinal)))
            .Where(c => c.Key is not (ZaIrp5Codes.GrossNonTaxable or "3697" or "3698" or ZaIrp5Codes.GrossTaxable
                or ZaIrp5Codes.ReimbursiveTravel or ZaIrp5Codes.ReimbursiveTravelNotTaxable or ZaIrp5Codes.ReimbursiveTravelTaxed))
            .Sum(c => c.Value);

    private static decimal EmployeeAmount(PayRunLine line, string code) =>
        line.Za?.Statutory.Where(s => s.Code == code).Sum(s => s.Employee) ?? 0m;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
