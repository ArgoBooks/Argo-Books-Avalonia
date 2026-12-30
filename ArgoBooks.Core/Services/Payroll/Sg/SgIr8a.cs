using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Something to fix before the IR8A file is made. A pay item without a box has no employee id.</summary>
/// <param name="Kind">One of <see cref="SgIr8a.NoDateOfBirth"/>, <see cref="SgIr8a.NoIr8aBox"/>, <see cref="SgIr8a.DuplicateId"/> or <see cref="SgIr8a.PostalCode"/>.</param>
public record SgIr8aProblem(string EmployeeId, string Kind);

/// <summary>Works out each employee's IR8A for a calendar year from the approved pay runs and the months typed in from before Argo Books.</summary>
public static class SgIr8a
{
    public const string NoDateOfBirth = "no-date-of-birth";

    public const string NoIr8aBox = "no-ir8a-box";

    public const string DuplicateId = "duplicate-id";

    public const string PostalCode = "postal-code";

    /// <summary>The IR8A of everyone paid in the year, in the order the employees were added; someone whose IR21 reports the year is marked <see cref="SgIr8aFigures.OnIr21"/>.</summary>
    public static IReadOnlyList<SgIr8aFigures> For(CompanyData data, int year) =>
        PaidIn(data, year).Select(e => ForEmployee(data, e, year)).ToList();

    public static SgIr8aFigures ForEmployee(CompanyData data, Employee employee, int year)
    {
        SgEmployee sg = employee.Sg ?? new SgEmployee();
        var boxes = new Dictionary<SgIr8aBox, decimal>();
        decimal employeeCpf = 0m, donations = 0m, mosqueBuildingFund = 0m;

        List<(SgPayLine Line, DateTime WageMonth)> paid = [.. LinesWithMonths(data, employee.Id, year)];
        foreach (SgPayLine line in paid.Select(p => p.Line))
        {
            foreach (SgEarning earning in line.Earnings)
            {
                boxes[earning.Ir8aBox] = boxes.GetValueOrDefault(earning.Ir8aBox) + earning.Amount;
            }

            foreach (PayrollStatutoryLine statutory in line.Statutory)
            {
                switch (statutory.Code)
                {
                    case SgStatutoryCodes.Cpf or SgStatutoryCodes.CpfAwTopUp:
                        employeeCpf += statutory.Employee;
                        break;
                    case SgStatutoryCodes.Mbmf:
                        mosqueBuildingFund += statutory.Employee;
                        break;
                    case SgStatutoryCodes.Cdac or SgStatutoryCodes.Ecf or SgStatutoryCodes.Sinda or SgStatutoryCodes.CommunityChest:
                        donations += statutory.Employee;
                        break;
                }
            }

            // MUIS counts MBMF's Mendaki part as a donation and only the rest toward the Mosque Building Fund.
            donations += line.MbmfMendaki;
            mosqueBuildingFund -= line.MbmfMendaki;
        }

        // A month both typed in and run in Argo Books counts once, from its pay run, as the AW ceiling counts it.
        HashSet<int> monthsRun = [.. paid.Select(p => p.WageMonth.Month)];
        List<SgEarlierMonth> earlierMonths = sg.EarlierMonths.Where(m => m.Month.Year == year && !monthsRun.Contains(m.Month.Month)).ToList();
        bool paysMbmf = PaysMbmf(sg);
        foreach (SgEarlierMonth month in earlierMonths)
        {
            employeeCpf += month.CpfEmployee;
            if (paysMbmf)
            {
                donations += month.MbmfMendaki;
                mosqueBuildingFund += month.FundAmount - month.MbmfMendaki;
            }
            else
            {
                donations += month.FundAmount;
            }
        }

        if (sg.EarlierIr8a.FirstOrDefault(i => i.Year == year) is { } earlier)
        {
            Add(boxes, SgIr8aBox.Salary, earlier.Salary);
            Add(boxes, SgIr8aBox.Bonus, earlier.Bonus);
            Add(boxes, SgIr8aBox.DirectorFees, earlier.DirectorFees);
            Add(boxes, SgIr8aBox.Allowances, earlier.Allowances);
            Add(boxes, SgIr8aBox.Commission, earlier.Commission);
            Add(boxes, SgIr8aBox.LumpSum, earlier.LumpSum);
        }
        else
        {
            // Without the earlier months' IR8A amounts their wages still have to be reported somewhere.
            Add(boxes, SgIr8aBox.Salary, earlierMonths.Sum(m => m.Ow));
            Add(boxes, SgIr8aBox.Bonus, earlierMonths.Sum(m => m.Aw));
        }

        bool local = HasLocalAddress(employee);
        DateTime? lastDay = employee.EndDate ?? sg.Leaving?.LastDay;

        return new SgIr8aFigures(
            employee.Id,
            employee.Name.Trim(),
            SgIds.TypeOf(sg),
            SgIds.Normalize(sg.IdNumber),
            sg.Sex,
            sg.DateOfBirth,
            sg.JobTitle.Trim(),
            local ? employee.Address.Street.Trim() : string.Empty,
            local ? SgIds.Normalize(employee.Address.ZipCode) : string.Empty,
            sg.BankName.Trim(),
            Commencement(employee.StartDate, year),
            lastDay is { } last && last.Year == year ? last.Date : null,
            boxes.GetValueOrDefault(SgIr8aBox.Salary),
            boxes.GetValueOrDefault(SgIr8aBox.Bonus),
            boxes.GetValueOrDefault(SgIr8aBox.DirectorFees),
            boxes.GetValueOrDefault(SgIr8aBox.Allowances),
            boxes.GetValueOrDefault(SgIr8aBox.Commission),
            boxes.GetValueOrDefault(SgIr8aBox.LumpSum),
            boxes.GetValueOrDefault(SgIr8aBox.LossOfOffice),
            boxes.GetValueOrDefault(SgIr8aBox.Pension),
            sg.Benefits.FirstOrDefault(b => b.Year == year)?.Total ?? 0m,
            employeeCpf,
            donations,
            mosqueBuildingFund,
            // An excess is claimed back from CPF Board, so IR8A d6 stays at nothing.
            0m,
            OnIr21(sg, year));
    }

    /// <summary>Each employee's Appendix 8A benefits for the year, by employee id, for those who have any.</summary>
    public static IReadOnlyDictionary<string, SgYearBenefits> Benefits(CompanyData data, int year) =>
        PaidIn(data, year)
            .Select(e => (e.Id, Benefits: e.Sg!.Benefits.FirstOrDefault(b => b.Year == year)))
            .Where(p => p.Benefits is { Total: > 0m })
            .ToDictionary(p => p.Id, p => p.Benefits!, StringComparer.Ordinal);

    /// <summary>What stops the year's IR8A file, for everyone the file includes.</summary>
    public static IReadOnlyList<SgIr8aProblem> Problems(CompanyData data, int year)
    {
        var problems = new List<SgIr8aProblem>();
        if (data.Settings.Company.SgPayroll?.PayItems.Any(i => i.Ir8aBox == SgIr8aBox.Unset) == true)
        {
            problems.Add(new SgIr8aProblem(string.Empty, NoIr8aBox));
        }

        List<Employee> filed = PaidIn(data, year).Where(e => !OnIr21(e.Sg!, year)).ToList();
        HashSet<string> sharedIds = filed
            .Select(e => SgIds.Normalize(e.Sg!.IdNumber))
            .Where(id => id.Length > 0)
            .GroupBy(id => id, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);

        foreach (Employee employee in filed)
        {
            SgEmployee sg = employee.Sg!;
            if (sg.DateOfBirth == null)
            {
                problems.Add(new SgIr8aProblem(employee.Id, NoDateOfBirth));
            }

            if (LinesIn(data, employee.Id, year).Any(l => l.Earnings.Any(e => e.Ir8aBox == SgIr8aBox.Unset)))
            {
                problems.Add(new SgIr8aProblem(employee.Id, NoIr8aBox));
            }

            if (sharedIds.Contains(SgIds.Normalize(sg.IdNumber)))
            {
                problems.Add(new SgIr8aProblem(employee.Id, DuplicateId));
            }

            if (IsLocal(employee) && !SgIds.IsPostalCode(employee.Address.ZipCode))
            {
                problems.Add(new SgIr8aProblem(employee.Id, PostalCode));
            }
        }

        return problems;
    }

    private static IEnumerable<Employee> PaidIn(CompanyData data, int year) =>
        data.Employees.Where(e => e.Sg is { } sg
                                  && (LinesIn(data, e.Id, year).Any()
                                      || sg.EarlierMonths.Any(m => m.Month.Year == year)
                                      || sg.EarlierIr8a.Any(i => i.Year == year)));

    private static IEnumerable<SgPayLine> LinesIn(CompanyData data, string employeeId, int year) =>
        LinesWithMonths(data, employeeId, year).Select(p => p.Line);

    // The year goes by the wage month, since IRAS counts pay in the year it is earned even when it is paid in January.
    private static IEnumerable<(SgPayLine Line, DateTime WageMonth)> LinesWithMonths(CompanyData data, string employeeId, int year) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId))
            .SelectMany(r => r.Lines
                .Where(l => l.EmployeeId == employeeId && l.Sg != null)
                .Select(l => (Line: l.Sg!, WageMonth: WageMonth(l.Sg!, r))))
            .Where(p => p.WageMonth.Year == year);

    private static DateTime WageMonth(SgPayLine line, PayRun run) => line.WageMonth.Year > 1 ? line.WageMonth : run.PeriodEnd;

    private static void Add(Dictionary<SgIr8aBox, decimal> boxes, SgIr8aBox box, decimal amount) =>
        boxes[box] = boxes.GetValueOrDefault(box) + amount;

    private static bool PaysMbmf(SgEmployee sg) =>
        sg.Muslim && sg.Funds.FirstOrDefault(f => f.Fund == SgFund.Mbmf) is not { Mode: SgFundMode.OptedOut };

    private static bool OnIr21(SgEmployee sg, int year) =>
        sg.Leaving?.Ir21 is { FiledOn: not null } ir21 && ir21.IncludesYears.Contains(year);

    // IRAS asks for the start date only when it falls in the year, or before 1969 when its records begin.
    private static DateTime? Commencement(DateTime? start, int year) =>
        start is { } day && (day.Year == year || day.Year < 1969) ? day.Date : null;

    // The import file takes local addresses only; the employee window has no country box, so an address without one is local.
    private static bool IsLocal(Employee employee)
    {
        string country = employee.Address.Country.Trim();
        return employee.Address.Street.Trim().Length > 0
               && (country.Length == 0 || country.Equals("Singapore", StringComparison.OrdinalIgnoreCase)
                   || country.Equals("SG", StringComparison.OrdinalIgnoreCase) || country.Equals("SGP", StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasLocalAddress(Employee employee) => IsLocal(employee) && SgIds.IsPostalCode(employee.Address.ZipCode);
}
