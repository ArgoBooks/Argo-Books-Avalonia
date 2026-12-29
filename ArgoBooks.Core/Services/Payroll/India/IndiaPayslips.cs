using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Puts an Indian payslip together from a pay run line's stored figures, so a reprint matches what the employee was given.</summary>
public static class IndiaPayslips
{
    public static IndiaPayslip For(CompanyData data, PayRun run, PayRunLine line)
    {
        var company = data.Settings.Company;
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        List<PayRunLine> earlier = IndiaPayrollService.EarlierThisTaxYear(data, line.EmployeeId, run);
        List<PayRunLine> yearToDate = [.. earlier, line];
        int days = (run.PeriodEnd.Date - run.PeriodStart.Date).Days + 1;

        var earnings = new List<IndiaPayslipLine>
        {
            new("Salary", line.BasePay, yearToDate.Sum(l => l.BasePay)),
            new("Bonus", line.Bonus, yearToDate.Sum(l => l.Bonus)),
        };

        // One row per kind of deduction, so a month without one still shows what the year has taken.
        var deductions = yearToDate
            .SelectMany(l => l.India?.Statutory ?? [])
            .Where(s => s.Employee != 0)
            .Select(s => s.Name)
            .Distinct()
            .Select(name => new IndiaPayslipLine(name,
                EmployeeAmount(line, name),
                yearToDate.Sum(l => EmployeeAmount(l, name))))
            .ToList();

        var employerCosts = (line.India?.Statutory ?? [])
            .Where(s => s.Employer != 0)
            .GroupBy(s => s.Name)
            .Select(g => new IndiaEmployerCost(g.Key, g.Sum(s => s.Employer)))
            .ToList();

        return new IndiaPayslip
        {
            CompanyName = company.Name,
            CompanyAddress = [company.Address ?? string.Empty, string.Join(", ", new[] { company.City, company.ProvinceState, company.PostalCode }.Where(p => !string.IsNullOrWhiteSpace(p)))],
            PeriodStart = run.PeriodStart,
            PeriodEnd = run.PeriodEnd,
            PayDate = run.PayDate,
            EmployeeName = line.EmployeeName,
            Pan = employee?.India?.Pan ?? string.Empty,
            DaysInMonth = days,
            DaysPaid = days,
            Earnings = earnings,
            Deductions = deductions,
            EmployerCosts = employerCosts,
            TaxYear = IndiaTaxYear.Label(run.PayDate),
            NewTaxRegime = (line.India?.IncomeTax?.Regime ?? employee?.India?.TaxRegime) != IndiaTaxRegime.Old,
            TaxForYear = line.India?.IncomeTax is { TaxForYear: > 0m } tax ? tax.TaxForYear : null,
            TaxTakenSoFar = line.India?.IncomeTax?.TakenSoFar ?? 0m,
            RateEdition = run.RateEditionId,
        };
    }

    private static decimal EmployeeAmount(PayRunLine line, string name) =>
        line.India?.Statutory.Where(s => s.Name == name).Sum(s => s.Employee) ?? 0m;
}
