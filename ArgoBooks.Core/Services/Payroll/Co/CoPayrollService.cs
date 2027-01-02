using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Payroll.Co;

/// <summary>One subsystem's share of a month's PILA, keyed eps, colpensiones, afp, arl, ccf, icbf or sena: who is paid, the employee and employer parts, and the total.</summary>
public sealed record CoPilaPart(string Subsystem, string Administrators, decimal Employee, decimal Employer)
{
    public decimal Total => Employee + Employer;
}

/// <summary>Builds, approves and totals Colombian pay runs, and the month's PILA and nómina electrónica.</summary>
public static class CoPayrollService
{
    public const string EditionPrefix = "CO-";

    public const string Pila = "pila";
    public const string Dian = "dian";
    public const string Cesantias = "cesantias";

    public static bool IsColombian(PayRun run) => run.RateEditionId.StartsWith(EditionPrefix, StringComparison.Ordinal);

    /// <summary>The employer's NIT: the one DIAN e-invoicing uses, or else the Colombian tax registration's number.</summary>
    public static string? EmployerNit(CompanyData data) =>
        data.Settings.EInvoicing?.Colombia?.Nit is { Length: > 0 } nit
            ? nit
            : data.Settings.Company.SalesTaxRegistrations?.FirstOrDefault(r => r.Country == "CO")?.Number;

    /// <summary>The month a run pays, which is the month its period ends in.</summary>
    public static DateTime MonthOf(PayRun run) => new(run.PeriodEnd.Year, run.PeriodEnd.Month, 1);

    /// <summary>A draft run for the month, one line for each employee given inputs.</summary>
    public static PayRun Build(CompanyData data, DateTime month, DateTime payDate, IReadOnlyDictionary<string, CoPayInputs> inputs, CoPayrollRates rates)
    {
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        var first = new DateTime(month.Year, month.Month, 1);
        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate.Date,
            PeriodStart = first,
            PeriodEnd = first.AddMonths(1).AddDays(-1),
            RateEditionId = rates.EditionId,
            Status = PayRunStatus.Draft,
        };
        foreach (Employee employee in data.Employees.Where(e => e is { IsArchived: false, Co: not null } && inputs.ContainsKey(e.Id)))
        {
            CoPayInputs input = inputs[employee.Id];
            CoPayLine line = CoPayrollCalculator.Calculate(employee.Co!, input, setup, rates, payDate);
            if (input.Prima == null && first.Month is 6 or 12 && line.PrimaProvision > 0)
                line = CoPayrollCalculator.Calculate(employee.Co!, input with { Prima = PrimaFor(data, employee, first, line.PrimaProvision) }, setup, rates, payDate);
            run.Lines.Add(new PayRunLine
            {
                EmployeeId = employee.Id,
                EmployeeName = employee.Name,
                Province = employee.Province,
                PayPeriodsPerYear = 12,
                BasePay = line.Salary,
                GrossPay = line.Earned,
                NetPay = line.Net,
                Co = line,
            });
        }
        return run;
    }

    /// <summary>
    /// Locks the run, keeps it with the company's pay runs and records each employee's net pay as a wage expense.
    /// Returns the expenses, or null when the month already has a standing run, which has to be voided before the month runs again.
    /// </summary>
    public static List<Expense>? Approve(CompanyData data, PayRun run, DateTime at)
    {
        if (StandingRun(data, MonthOf(run)) is { } standing && standing != run)
            return null;
        if (!data.PayRuns.Contains(run))
        {
            // A void written after the draft was built can have taken its number.
            if (data.PayRuns.Any(r => r.Id == run.Id))
                run.Id = new IdGenerator(data).NextPayRunId();
            data.PayRuns.Add(run);
        }
        List<Expense> expenses = new PayrollService().ApproveAndRecord(data, run);
        run.ApprovedAt = at;
        return expenses;
    }

    /// <summary>The month's approved run that no void has cancelled, if there is one.</summary>
    public static PayRun? StandingRun(CompanyData data, DateTime month) =>
        data.PayRuns.FirstOrDefault(r => IsColombian(r) && r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 }
                                         && MonthOf(r) == new DateTime(month.Year, month.Month, 1));

    /// <summary>The month's lines from the standing run.</summary>
    public static List<PayRunLine> LinesFor(CompanyData data, DateTime month) =>
        StandingRun(data, month)?.Lines.Where(l => l.Co != null).ToList() ?? [];

    /// <summary>The month's PILA, one part for each subsystem, in the order the planilla lists them.</summary>
    public static List<CoPilaPart> PilaParts(CompanyData data, DateTime month)
    {
        List<PayRunLine> lines = LinesFor(data, month);
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        string Funds(Func<CoEmployee, string> of) =>
            string.Join(", ", lines.Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId)?.Co).OfType<CoEmployee>().Select(of).Where(n => n.Length > 0).Distinct());
        decimal Sum(Func<CoPayLine, decimal> of) => lines.Sum(l => of(l.Co!));

        CoPayrollRates rates = CoPayrollRates.For(month) ?? CoPayrollRates.Latest;
        var pension = new CoPilaPart("afp", Funds(c => c.PensionFund), Sum(c => c.Pension + c.Solidarity), Sum(c => c.EmployerPension));
        List<CoPilaPart> parts = [new CoPilaPart("eps", Funds(c => c.Eps), Sum(c => c.Health), Sum(c => c.EmployerHealth))];
        if (new DateTime(month.Year, month.Month, 1) >= rates.PensionReformStartsOn)
        {
            // From the reform, the pension on the first 2.3 minimum wages of every IBC goes to Colpensiones and only the rest to the fund.
            decimal employee = 0m, employer = 0m;
            foreach (CoPayLine co in lines.Select(l => l.Co!))
            {
                decimal total = co.Pension + co.EmployerPension;
                decimal share = Math.Min(total, co.ColpensionesPart);
                decimal employeeShare = total == 0 ? 0m : Math.Round(share * co.Pension / total, 0, MidpointRounding.AwayFromZero);
                employee += employeeShare;
                employer += share - employeeShare;
            }
            parts.Add(new CoPilaPart("colpensiones", "Colpensiones", employee, employer));
            pension = pension with { Employee = pension.Employee - employee, Employer = pension.Employer - employer };
        }
        parts.Add(pension);
        return
        [
            .. parts,
            new CoPilaPart("arl", setup.Arl, 0m, Sum(c => c.Arl)),
            new CoPilaPart("ccf", setup.Caja, 0m, Sum(c => c.Caja)),
            new CoPilaPart("icbf", "ICBF", 0m, Sum(c => c.Icbf)),
            new CoPilaPart("sena", "SENA", 0m, Sum(c => c.Sena)),
        ];
    }

    /// <summary>The PILA still to pay for every month a standing run paid by the day.</summary>
    public static decimal PilaOwed(CompanyData data, DateTime day) =>
        data.PayRuns
            .Where(r => IsColombian(r) && r.Status == PayRunStatus.Approved && r.PayDate.Date <= day.Date)
            .Select(MonthOf).Distinct()
            .Where(m => PilaPaid(data, m) == null)
            .Sum(m => PilaParts(data, m).Sum(p => p.Total));

    /// <summary>The last day to pay the month's PILA: a business day of the next month set by the last two digits of the NIT (Decreto 780 de 2016 art. 3.2.2.1).</summary>
    public static DateTime PilaDueDate(string? nit, DateTime month) =>
        CoHolidays.BusinessDay(new DateTime(month.Year, month.Month, 1).AddMonths(1), PilaBusinessDay(nit));

    /// <summary>Which business day of the month the PILA falls on, from the 2nd for a NIT ending 00 to 07 to the 16th for one ending 94 to 99.</summary>
    public static int PilaBusinessDay(string? nit)
    {
        string digits = DianIds.Digits(nit);
        int lastTwo = digits.Length >= 2 ? int.Parse(digits[^2..]) : 0;
        int[] upTo = [7, 14, 21, 28, 35, 42, 49, 56, 63, 69, 75, 81, 87, 93, 99];
        return Array.FindIndex(upTo, limit => lastTwo <= limit) + 2;
    }

    /// <summary>
    /// The prima de servicios June or December pays (CST art. 306): what the half year's standing runs set aside, with this month's,
    /// and a month's share at this month's pay for each month worked before the business ran payroll in Argo.
    /// </summary>
    public static decimal PrimaFor(CompanyData data, Employee employee, DateTime month, decimal provision)
    {
        var first = new DateTime(month.Year, month.Month <= 6 ? 1 : 7, 1);
        var current = new DateTime(month.Year, month.Month, 1);
        List<(DateTime Month, CoPayLine Line)> earlier = StandingLines(data, employee.Id).Where(x => x.Month >= first && x.Month < current).ToList();
        decimal total = provision + earlier.Sum(x => x.Line.PrimaProvision);
        DateTime firstRun = earlier.Count == 0 ? current : earlier.Min(x => x.Month);
        DateTime start = employee.StartDate?.Date ?? DateTime.MinValue;
        for (DateTime m = first; m < firstRun; m = m.AddMonths(1))
        {
            if (start >= m.AddMonths(1))
                continue;
            int days = start > m ? 30 - Math.Min(start.Day, 30) + 1 : 30;
            total += Math.Round(provision * days / 30m, 0, MidpointRounding.AwayFromZero);
        }
        return total;
    }

    /// <summary>
    /// An employee's cesantías for a year and the days they cover: brought from before Argo, or a month's pay for every 360 days worked (CST art. 249).
    /// The pay is the last monthly salary with the transport allowance when the salary stayed the same for the last three months and nothing
    /// variable was paid, and the year's average otherwise (CST art. 253). Months before the year's first run in Argo count from the start date.
    /// </summary>
    public static (decimal Amount, int Days) CesantiasFor(CompanyData data, Employee employee, int year)
    {
        if (employee.Co is { OpeningCesantias: > 0 } co && co.OpeningYear == year)
            return (co.OpeningCesantias, co.OpeningDays);
        List<(DateTime Month, CoPayLine Line)> lines = StandingLines(data, employee.Id).Where(x => x.Month.Year == year).OrderBy(x => x.Month).ToList();
        if (lines.Count == 0)
            return (0m, 0);

        int worked = lines.Sum(x => x.Line.Days);
        int days = worked;
        DateTime start = employee.StartDate?.Date ?? DateTime.MinValue;
        for (DateTime m = new(year, 1, 1); m < lines[0].Month; m = m.AddMonths(1))
        {
            if (start < m.AddMonths(1))
                days += start > m ? 30 - Math.Min(start.Day, 30) + 1 : 30;
        }
        days = Math.Min(360, days);
        if (lines.All(x => x.Line.CesantiasProvision == 0))
            return (0m, days);

        (DateTime lastMonth, CoPayLine last) = lines[^1];
        bool variable = lines.Any(x => x.Line.NightPay != 0 || x.Line.HolidayPay != 0 || x.Line.OvertimePay != 0);
        bool unchanged = last.MonthlySalary > 0 && lines.Where(x => x.Month > lastMonth.AddMonths(-3)).All(x => x.Line.MonthlySalary == last.MonthlySalary);
        decimal monthly = !variable && unchanged
            ? last.MonthlySalary + last.MonthlyTransport
            : worked == 0 ? 0m : lines.Sum(x => x.Line.Salary + x.Line.NightPay + x.Line.HolidayPay + x.Line.OvertimePay + x.Line.TransportAllowance) * 30m / worked;
        return (Math.Round(monthly * days / 360m, 0, MidpointRounding.AwayFromZero), days);
    }

    /// <summary>
    /// The cesantías deposited in the employee's fund during the month. That month's nómina electrónica reports them as earned, since DIAN leaves the
    /// period to the employer as long as the deposit comes first (Oficio 900657 de 2022).
    /// </summary>
    public static decimal CesantiasDeposited(CompanyData data, string employeeId, DateTime month)
    {
        if (data.Employees.FirstOrDefault(e => e.Id == employeeId) is not { } employee || data.CoPayrollFilings is not { } filings)
            return 0m;
        return filings.Payments
            .Where(p => p.AgencyId == Cesantias && p.PaidOn.Year == month.Year && p.PaidOn.Month == month.Month)
            .Sum(p => CesantiasFor(data, employee, p.PeriodStart.Year).Amount);
    }

    /// <summary>What the month's nómina electrónica for the line reports as earned: the month's pay and any cesantías deposited in it.</summary>
    public static decimal NominaEarned(CompanyData data, string employeeId, DateTime month, CoPayLine line) =>
        line.Earned + CesantiasDeposited(data, employeeId, month);

    private static IEnumerable<(DateTime Month, CoPayLine Line)> StandingLines(CompanyData data, string employeeId) =>
        data.PayRuns
            .Where(r => IsColombian(r) && r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 })
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Co != null).Select(l => (MonthOf(r), l.Co!)));

    /// <summary>The last day to send the month's nómina electrónica: the tenth calendar day of the next month (Resolución 000013 de 2021 art. 8).</summary>
    public static DateTime NominaDueDate(DateTime month) => new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(9);

    /// <summary>The month's PILA payment, once recorded.</summary>
    public static PayrollPayment? PilaPaid(CompanyData data, DateTime month) =>
        data.CoPayrollFilings?.Payments.FirstOrDefault(p => p.AgencyId == Pila && p.PeriodStart == new DateTime(month.Year, month.Month, 1));

    /// <summary>Every nómina electrónica document of the month, replaced ones and notas de ajuste included.</summary>
    public static List<CoNominaDocument> Documents(CompanyData data, DateTime month) =>
        data.CoPayrollFilings?.Documents.Where(d => d.Month == new DateTime(month.Year, month.Month, 1)).ToList() ?? [];

    /// <summary>The CUNE of a document, worked out from its own figures.</summary>
    public static string CuneFor(CoNominaDocument document, string employerNit, string softwarePin, bool production) =>
        DianHashes.Cune(document.Number, document.IssuedAt, document.Earned, document.Deductions, document.Earned - document.Deductions,
            employerNit, document.DocumentNumber, document.Kind != CoNominaKind.Individual, softwarePin, production);
}

/// <summary>Colombia's national holidays, with the ones Ley 51 de 1983 moves to the next Monday.</summary>
public static class CoHolidays
{
    public static bool IsHoliday(DateTime day) => For(day.Year).Contains(day.Date);

    public static bool IsBusinessDay(DateTime day) => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(day);

    /// <summary>The nth business day of the month holding the day.</summary>
    public static DateTime BusinessDay(DateTime month, int n)
    {
        DateTime day = new(month.Year, month.Month, 1);
        int count = 0;
        while (true)
        {
            if (IsBusinessDay(day) && ++count == n)
                return day;
            day = day.AddDays(1);
        }
    }

    public static HashSet<DateTime> For(int year)
    {
        DateTime easter = Easter(year);
        DateTime Monday(int month, int day)
        {
            DateTime date = new(year, month, day);
            return date.DayOfWeek == DayOfWeek.Monday ? date : date.AddDays(((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7);
        }

        return
        [
            new DateTime(year, 1, 1), new DateTime(year, 5, 1), new DateTime(year, 7, 20), new DateTime(year, 8, 7),
            new DateTime(year, 12, 8), new DateTime(year, 12, 25),
            Monday(1, 6), Monday(3, 19), Monday(6, 29), Monday(8, 15), Monday(10, 12), Monday(11, 1), Monday(11, 11),
            easter.AddDays(-3), easter.AddDays(-2), easter.AddDays(43), easter.AddDays(64), easter.AddDays(71),
        ];
    }

    // The anonymous Gregorian algorithm.
    private static DateTime Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30, i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateTime(year, month, day);
    }
}
