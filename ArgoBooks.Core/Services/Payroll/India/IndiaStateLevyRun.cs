using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The parts of the state levies a pay run works out from the whole business rather than one employee's month: headcount, a welfare fund catch-up and the employer's top-up.</summary>
public static class IndiaStateLevyRun
{
    /// <summary>The most people employed in each state in any one month of the twelve ending with the wage month, by work state code.</summary>
    public static Dictionary<string, int> StaffByState(CompanyData data, DateTime wageMonth)
    {
        DateTime last = MonthOf(wageMonth);
        Dictionary<string, DateTime> lastPaid = LastPaidMonths(data);
        var most = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int back = 11; back >= 0; back--)
        {
            DateTime month = last.AddMonths(-back);
            foreach (IGrouping<string, Employee> state in data.Employees
                         .Where(e => EmployedIn(e, month, lastPaid))
                         .GroupBy(e => StateOf(e.Province), StringComparer.OrdinalIgnoreCase)
                         .Where(g => g.Key.Length > 0))
            {
                most[state.Key] = Math.Max(most.GetValueOrDefault(state.Key), state.Count());
            }
        }

        return most;
    }

    /// <summary>Adds what earlier months of the calendar year took short after a state such as Haryana raised its welfare fund late, recorded on the line so it is never taken twice.</summary>
    public static void AddCatchUp(CompanyData data, PayRun run, PayRunLine line, Employee employee, IndiaPayrollRateTable table, IndiaPayrollSetup setup)
    {
        if (line.India is not { } india || line.GrossPay <= 0m)
        {
            return;
        }

        string state = StateOf(string.IsNullOrWhiteSpace(line.Province) ? employee.Province : line.Province);
        if (setup.StateLevies.WelfareFundOff.Contains(state, StringComparer.OrdinalIgnoreCase)
            || !table.LabourWelfareFund.TryGetValue(state, out List<IndiaLabourWelfareFundRates>? versions)
            || !versions.Any(v => v.CatchUpWhenRaised))
        {
            return;
        }

        string? fund = setup.StateLevies.WelfareFunds.GetValueOrDefault(state);
        DateTime wageMonth = MonthOf(india.WageMonth == default ? run.PeriodEnd : india.WageMonth);
        DateTime wageEnd = wageMonth.AddMonths(1).AddDays(-1);
        string code = IndiaStatutoryCodes.LabourWelfareFund(state);
        List<PayRunLine> recorded = data.PayRuns
            .Where(r => r.Id != run.Id && r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == line.EmployeeId && l.India is { } other
                                                && other.WageMonth.Year == wageMonth.Year && MonthOf(other.WageMonth) <= wageMonth))
            .ToList();

        IEnumerable<(DateTime WageDate, IndiaStatutoryLine Line)> earlier = recorded.SelectMany(l =>
            l.India!.Statutory.Where(s => s.Code == code).Select(s => (MonthOf(l.India.WageMonth).AddMonths(1).AddDays(-1), s)));
        (decimal owedEmployee, decimal owedEmployer) = IndiaStateLevies.LabourWelfareFundCatchUp(earlier, d => table.LabourWelfareFundFor(state, d, fund), wageEnd);

        List<IndiaStatutoryLine> sameMonth = recorded.Where(l => MonthOf(l.India!.WageMonth) == wageMonth)
            .SelectMany(l => l.India!.Statutory.Where(s => s.Code == code))
            .ToList();
        decimal catchUpEmployee = Math.Max(0m, owedEmployee - sameMonth.Sum(s => s.CatchUpEmployee));
        decimal catchUpEmployer = Math.Max(0m, owedEmployer - sameMonth.Sum(s => s.CatchUpEmployer));
        if (catchUpEmployee + catchUpEmployer <= 0m || table.LabourWelfareFundFor(state, wageEnd, fund) is not { Levied: true } rates)
        {
            return;
        }

        IndiaStatutoryLine? lwf = india.Statutory.FirstOrDefault(s => s.Code == code);
        if (lwf == null)
        {
            lwf = new IndiaStatutoryLine
            {
                Code = code,
                Name = rates.Name,
                AgencyId = string.IsNullOrWhiteSpace(rates.Fund) ? IndiaStatutoryCodes.AgencyFor(code) : $"{code}/{rates.Fund.ToLowerInvariant()}",
                AgencyName = rates.AgencyNameOrDefault(),
                Wages = line.GrossPay,
            };
            india.Statutory.Add(lwf);
        }

        lwf.Employee += catchUpEmployee;
        lwf.Employer += catchUpEmployer;
        lwf.CatchUpEmployee += catchUpEmployee;
        lwf.CatchUpEmployer += catchUpEmployer;
        line.NetPay -= catchUpEmployee;
    }

    /// <summary>Adds what the month's employer contributions, recorded runs included, fall short of a state's least amount for the establishment, as in Madhya Pradesh, shared over the run's members.</summary>
    /// <returns>The top-up added for each welfare fund, by the body it is paid to.</returns>
    public static Dictionary<string, decimal> AddTopUps(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, IndiaPayrollRateTable table)
    {
        var added = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        DateTime wageEnd = MonthOf(run.PeriodEnd).AddMonths(1).AddDays(-1);
        foreach (IGrouping<string, IndiaStatutoryLine> fund in run.Lines
                     .SelectMany(l => l.India?.Statutory ?? [])
                     .Where(s => s.Code.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal))
                     .GroupBy(s => s.AgencyId, StringComparer.OrdinalIgnoreCase))
        {
            string code = fund.First().Code;
            string state = code[IndiaStatutoryCodes.LabourWelfareFundPrefix.Length..];
            int slash = fund.Key.IndexOf('/');
            string? fundId = slash >= 0 ? fund.Key[(slash + 1)..] : null;
            if (table.LabourWelfareFundFor(state, wageEnd, fundId) is not { Levied: true, EmployerMinimum: not null } rates)
            {
                continue;
            }

            List<IndiaStatutoryLine> members = [.. fund.Where(s => s.Employer > 0m)];
            decimal before = earlierThisWageMonth.SelectMany(l => l.India?.Statutory ?? [])
                .Where(s => string.Equals(s.AgencyId, fund.Key, StringComparison.OrdinalIgnoreCase))
                .Sum(s => s.Employer);
            decimal topUp = IndiaStateLevies.EmployerTopUp(rates, before + members.Sum(s => s.Employer));
            if (topUp <= 0m || members.Count == 0)
            {
                continue;
            }

            Share(members, topUp);
            added[fund.Key] = topUp;
        }

        return added;
    }

    // Each member takes a share in proportion to their own employer amount, in whole rupees where the top-up is whole, with what is left going to the largest remainders.
    private static void Share(List<IndiaStatutoryLine> members, decimal topUp)
    {
        decimal unit = topUp == decimal.Truncate(topUp) ? 1m : 0.01m;
        decimal basis = members.Sum(s => s.Employer);
        var exact = members.Select(s => topUp * s.Employer / basis).ToList();
        var shares = exact.Select(e => decimal.Floor(e / unit) * unit).ToList();
        decimal left = topUp - shares.Sum();
        foreach (int i in Enumerable.Range(0, members.Count).OrderByDescending(i => exact[i] - shares[i]).ThenBy(i => i))
        {
            if (left < unit)
            {
                break;
            }

            shares[i] += unit;
            left -= unit;
        }

        for (int i = 0; i < members.Count; i++)
        {
            members[i].Employer += shares[i];
            members[i].TopUp += shares[i];
        }
    }

    // An archived employee with no leaving date counts up to the last month a recorded run paid them, since archiving is how someone gone is put away.
    private static bool EmployedIn(Employee employee, DateTime month, Dictionary<string, DateTime> lastPaid)
    {
        DateTime end = month.AddMonths(1).AddDays(-1);
        if (employee.StartDate is { } start && start.Date > end)
        {
            return false;
        }

        if (employee.EndDate is { } left)
        {
            return left.Date >= month;
        }

        return !employee.IsArchived || (lastPaid.TryGetValue(employee.Id, out DateTime paid) && paid >= month);
    }

    private static Dictionary<string, DateTime> LastPaidMonths(CompanyData data) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Select(l => (l.EmployeeId, Month: MonthOf(l.India is { WageMonth.Year: > 1 } india ? india.WageMonth : r.PeriodEnd))))
            .GroupBy(p => p.EmployeeId)
            .ToDictionary(g => g.Key, g => g.Max(p => p.Month));

    /// <summary>The state code a work state is kept under, as the levies look it up.</summary>
    public static string StateOf(string? region) =>
        string.IsNullOrWhiteSpace(region) ? string.Empty : RegionCodes.Known("India", region) ?? region.Trim().ToUpperInvariant();

    private static DateTime MonthOf(DateTime day) => new(day.Year, day.Month, 1);
}
