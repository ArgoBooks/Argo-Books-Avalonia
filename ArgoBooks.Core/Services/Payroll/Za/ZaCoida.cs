using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>One person's earnings for the Return of Earnings, before and after the year's maximum.</summary>
public sealed record ZaCoidaPerson(Employee Employee, decimal Earnings, decimal Capped);

/// <summary>The figures the employer types into the Compensation Fund's Return of Earnings for an assessment year, 1 March to the end of February.</summary>
/// <param name="AssessmentYear">Named by the year it ends, as tax years are, such as 2027 for 2026/27.</param>
/// <param name="EmployeesTotal">The employees' capped earnings, directors and members left out.</param>
/// <param name="Headcount">The employees and directors paid in each month of the year, March first.</param>
/// <param name="Projection">The next year's estimate, this year's capped earnings.</param>
public sealed record ZaCoidaReturn(
    int AssessmentYear, IReadOnlyList<ZaCoidaPerson> Employees, IReadOnlyList<ZaCoidaPerson> Directors, decimal EmployeesTotal,
    decimal DirectorsTotal, IReadOnlyList<(DateTime Month, int Employees, int Directors)> Headcount, decimal Projection);

/// <summary>Works out the COIDA Return of Earnings figures, which Argo Books shows for the employer to type in rather than filing them.</summary>
public static class ZaCoida
{
    private static readonly HashSet<ZaPayItemKind> EarningsKinds =
    [
        ZaPayItemKind.Salary, ZaPayItemKind.Wages, ZaPayItemKind.Overtime, ZaPayItemKind.Sunday, ZaPayItemKind.PublicHoliday,
        ZaPayItemKind.DaysWithoutPay, ZaPayItemKind.LeavePay, ZaPayItemKind.Commission, ZaPayItemKind.Bonus, ZaPayItemKind.BackPay,
        ZaPayItemKind.Advance, ZaPayItemKind.OtherPay, ZaPayItemKind.LeavePayout,
    ];

    /// <summary>What a pay line adds to the return: pay for work, leaving out allowances, kilometre pay, fringe benefits and severance.</summary>
    public static decimal Earnings(IEnumerable<ZaPayItem> items) =>
        items.Where(i => EarningsKinds.Contains(i.Kind)).Sum(i => i.Amount);

    /// <param name="edition">The assessment year's edition, which gives the most of one person's earnings that counts.</param>
    /// <param name="asOf">The last pay date counted, for the year so far; null counts the whole year.</param>
    public static ZaCoidaReturn Return(CompanyData data, int assessmentYear, ZaPayrollRateTable edition, DateTime? asOf = null)
    {
        DateTime start = ZaTaxYear.Start(assessmentYear);
        DateTime yearEnd = ZaTaxYear.End(assessmentYear);
        DateTime last = asOf is { } day && day.Date < yearEnd ? day.Date : yearEnd;

        var lines = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= start && r.PayDate.Date <= last)
            .SelectMany(r => r.Lines.Where(l => l.Za != null).Select(l => (
                Month: new DateTime(r.PayDate.Year, r.PayDate.Month, 1),
                Line: l,
                Paid: r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId) && (l.GrossPay > 0m || l.Za!.CoidaEarnings > 0m))))
            .ToList();

        decimal cap = edition.Coida.MaximumEarnings;
        var people = data.Employees
            .Select(e => (Employee: e, Lines: lines.Where(x => x.Line.EmployeeId == e.Id).ToList()))
            .Where(p => p.Lines.Any(x => x.Paid) || p.Lines.Sum(x => x.Line.Za!.CoidaEarnings) != 0m)
            .Select(p =>
            {
                decimal earnings = p.Lines.Sum(x => x.Line.Za!.CoidaEarnings);
                return new ZaCoidaPerson(p.Employee, earnings, Math.Clamp(earnings, 0m, cap));
            })
            .ToList();
        List<ZaCoidaPerson> employees = people.Where(p => p.Employee.Za?.Director != true).ToList();
        List<ZaCoidaPerson> directors = people.Where(p => p.Employee.Za?.Director == true).ToList();

        Dictionary<string, bool> isDirector = data.Employees.DistinctBy(e => e.Id).ToDictionary(e => e.Id, e => e.Za?.Director == true, StringComparer.Ordinal);
        List<(DateTime Month, int Employees, int Directors)> headcount = Enumerable.Range(0, 12)
            .Select(i => start.AddMonths(i))
            .Select(month =>
            {
                List<bool> paid = lines.Where(x => x.Month == month && x.Paid && isDirector.ContainsKey(x.Line.EmployeeId))
                    .Select(x => x.Line.EmployeeId).Distinct().Select(id => isDirector[id]).ToList();
                return (Month: month, Employees: paid.Count(d => !d), Directors: paid.Count(d => d));
            })
            .ToList();

        decimal employeesTotal = employees.Sum(p => p.Capped);
        decimal directorsTotal = directors.Sum(p => p.Capped);
        return new ZaCoidaReturn(assessmentYear, employees, directors, employeesTotal, directorsTotal, headcount, employeesTotal + directorsTotal);
    }
}
