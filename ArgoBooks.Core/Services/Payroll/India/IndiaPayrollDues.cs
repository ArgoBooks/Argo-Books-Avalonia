using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.India;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>What a pay run owes one government body, and the day it must be paid by.</summary>
/// <param name="AgencyId">The body's id, as the run's statutory lines and its recorded payments key it.</param>
/// <param name="Code">The first statutory code paid to the body, such as "pf" or "pt:MH", which says what kind of levy it is.</param>
/// <param name="Due">The day it must be paid by, or null when the rates give no date.</param>
/// <param name="Checked">False when the date was not read on an official page.</param>
public sealed record IndiaRunDue(string AgencyId, string AgencyName, string Code, decimal Amount, DateTime? Due, bool Checked)
{
    /// <summary>The first day of the period the payment is for: the wage month for PF and ESI, the month the tax was taken for TDS, and the state's period for its levies.</summary>
    public DateTime PeriodStart { get; init; }

    /// <summary>The last day of that period.</summary>
    public DateTime PeriodEnd { get; init; }

    /// <summary>Whether the state's return is filed with the payment, as Maharashtra's Professional Tax is paid with Form III.</summary>
    public IndiaDueTask Task { get; init; } = IndiaDueTask.Pay;
}

/// <summary>Works out when each body is owed a pay run's amounts: PF and ESI on the 15th of the next month, TDS on the 7th, and each state's levies from its rates.</summary>
public static class IndiaPayrollDues
{
    public static List<IndiaRunDue> For(CompanyData data, PayRun run, IndiaPayrollRateTable? table)
    {
        DateTime wageMonth = new(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);
        DateTime wageEnd = wageMonth.AddMonths(1).AddDays(-1);
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        Dictionary<string, int>? staff = null;
        var dues = new List<IndiaRunDue>();

        foreach (IGrouping<string, (PayRunLine Line, IndiaStatutoryLine Statutory)> agency in run.Lines
                     .SelectMany(l => (l.India?.Statutory ?? []).Select(s => (Line: l, Statutory: s)))
                     .GroupBy(p => p.Statutory.AgencyId, StringComparer.OrdinalIgnoreCase))
        {
            decimal amount = agency.Sum(p => p.Statutory.Employee + p.Statutory.Employer);
            if (amount == 0m)
            {
                continue;
            }

            (PayRunLine line, IndiaStatutoryLine first) = agency.First();
            DateTime payMonth = new(run.PayDate.Year, run.PayDate.Month, 1);
            (DateTime? due, bool isChecked, IndiaLevyDue? rule) = agency.Key switch
            {
                // The EPF Scheme 2026 (paragraph 28(3)) and the ESI (General) Regulations 2026 (regulation 19) both give fifteen days from the end of the wage month.
                IndiaStatutoryCodes.Epfo or IndiaStatutoryCodes.Esic => (wageMonth.AddMonths(1).AddDays(14), true, null),
                IndiaStatutoryCodes.IncomeTax => (IndiaTds.DepositDue(run.PayDate), true, null),
                _ when table == null => (null, false, null),
                _ => StateDue(data, run, line, first.Code, agency.Key, table, setup, wageEnd, staff ??= IndiaStateLevyRun.StaffByState(data, run.PeriodEnd)),
            };

            // TDS is owed for the month the tax was taken, which is the month the salary was paid.
            (DateTime periodStart, DateTime periodEnd) = agency.Key == IndiaStatutoryCodes.IncomeTax
                ? (payMonth, payMonth.AddMonths(1).AddDays(-1))
                : rule != null ? (rule.PeriodStart(wageEnd), rule.PeriodEnd(wageEnd)) : (wageMonth, wageEnd);
            dues.Add(new IndiaRunDue(agency.Key, first.AgencyName, first.Code, amount, due, isChecked) { PeriodStart = periodStart, PeriodEnd = periodEnd, Task = rule?.Task ?? IndiaDueTask.Pay });
        }

        return dues;
    }

    /// <summary>The Professional Tax the state's recorded pay runs took in the tax year before the date's, which decides some states' return dates.</summary>
    public static decimal LastYearProfessionalTax(CompanyData data, string state, DateTime date)
    {
        DateTime start = IndiaTaxYear.Start(date).AddYears(-1);
        DateTime end = IndiaTaxYear.Start(date).AddDays(-1);
        string code = IndiaStatutoryCodes.ProfessionalTax(state);
        return data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= start && r.PayDate.Date <= end)
            .SelectMany(r => r.Lines)
            .SelectMany(l => l.India?.Statutory ?? [])
            .Where(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))
            .Sum(s => s.Employee);
    }

    private static (DateTime? Due, bool Checked, IndiaLevyDue? Rule) StateDue(CompanyData data, PayRun run, PayRunLine line, string code, string agencyId,
        IndiaPayrollRateTable table, IndiaPayrollSetup setup, DateTime wageEnd, Dictionary<string, int> staff)
    {
        List<IndiaLevyDue> dues;
        string state;
        if (code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal))
        {
            state = code[IndiaStatutoryCodes.ProfessionalTaxPrefix.Length..];
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            var input = new IndiaPayInput(employee ?? new Employee(), line, run.PayDate, run.PeriodStart, run.PeriodEnd, table, []) { Setup = setup, StaffByState = staff };
            if (IndiaStateLevies.ProfessionalTaxRatesFor(table, state, wageEnd, employee, IndiaStateLevies.ContextFor(input, null)) is not { } pt)
            {
                return (null, false, null);
            }

            decimal lastYearTax = LastYearProfessionalTax(data, state, run.PayDate);
            dues = setup.StateLevies.ProfessionalTaxLumpSumStates.Contains(state, StringComparer.OrdinalIgnoreCase) && pt.LumpSum is { Dues.Count: > 0 } lump
                ? lump.Dues
                : pt.Dues.Where(d => d.AppliesTo(lastYearTax, staff.TryGetValue(state, out int count) ? count : null)).ToList();
        }
        else if (code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal))
        {
            state = code[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..];
            int slash = agencyId.IndexOf('/');
            string? fund = slash >= 0 ? agencyId[(slash + 1)..] : setup.StateLevies.WelfareFunds.GetValueOrDefault(state);
            if (table.LabourWelfareFundFor(state, wageEnd, fund) is not { } lwf)
            {
                return (null, false, null);
            }

            dues = lwf.Dues.Where(d => d.AppliesTo(staff: staff.TryGetValue(state, out int count) ? count : null)).ToList();
        }
        else
        {
            return (null, false, null);
        }

        IndiaLevyDue? first = dues.Where(d => d.Task != IndiaDueTask.File).MinBy(d => d.DueDate(wageEnd, run.PayDate));
        return first == null ? (null, false, null) : (first.DueDate(wageEnd, run.PayDate), first.Checked, first);
    }
}
