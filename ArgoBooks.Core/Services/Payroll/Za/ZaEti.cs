using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>What one employee's calendar month gives the Employment Tax Incentive, as on the month's last day and from every recorded pay dated in it.</summary>
/// <param name="Month">The first day of the month.</param>
/// <param name="AgeAtMonthEnd">-1 when the birth date is unknown.</param>
/// <param name="IdOrPermit">Holds a South African or refugee ID or an asylum seeker permit.</param>
/// <param name="Excluded">Related to the owner or a domestic worker, either of which rules the incentive out.</param>
/// <param name="EmployedFrom">The ETI employment date, certificate code 3190.</param>
/// <param name="Paid">Paid remuneration in the month.</param>
/// <param name="Remuneration">The month's PAYE remuneration.</param>
/// <param name="OrdinaryHours">The month's ordinary hours; overtime, Sunday and public holiday hours count as pay but not as hours.</param>
/// <param name="BelowMinimumWage">Paid under the minimum wage, which cancels this employee's incentive for the month.</param>
/// <param name="QualifyingMonthsBefore">Qualifying months before this one, those before Argo Books included.</param>
/// <param name="DomesticWorker">Of the two exclusions, the domestic worker one, which decides the reason given.</param>
public sealed record ZaEtiEmployeeMonth(
    DateTime Month, int AgeAtMonthEnd, bool IdOrPermit, bool Excluded, DateTime EmployedFrom, bool Paid, decimal Remuneration,
    decimal OrdinaryHours, bool BelowMinimumWage, int QualifyingMonthsBefore, bool DomesticWorker = false);

/// <summary>One employee's incentive for a month.</summary>
/// <param name="Counts">The month uses one of the employee's 24 qualifying months.</param>
/// <param name="MonthNumber">Which qualifying month this is, or 0 when the month doesn't count.</param>
/// <param name="Reason">Why the month earns nothing, one of <see cref="ZaEtiReasons"/>; null when it earns the incentive.</param>
public sealed record ZaEtiResult(decimal Amount, bool Counts, int MonthNumber, string? Reason);

/// <summary>An employee's incentive for a month with the month's pay and ordinary hours it was worked from.</summary>
public sealed record ZaEtiEmployeeLine(Employee Employee, ZaEtiResult Result, decimal Remuneration, decimal Hours);

/// <summary>A month's incentive as the EMP201 declares it.</summary>
/// <param name="Utilised">What the month's pay runs took off PAYE through their ETI lines.</param>
public sealed record ZaEtiBalance(
    DateTime Month, decimal BroughtForward, decimal Calculated, decimal Utilised, decimal CarriedForward, IReadOnlyList<ZaEtiEmployeeLine> ByEmployee);

/// <summary>Why a month earns no Employment Tax Incentive, in English for the windows that show them to translate.</summary>
public static class ZaEtiReasons
{
    public const string Over29 = "Over 29";
    public const string Under18 = "Under 18";
    public const string NoId = "No South African ID or asylum seeker permit";
    public const string Connected = "Related to the owner";
    public const string DomesticWorker = "Domestic worker";
    public const string BelowMinimumWage = "Paid below the minimum wage";
    public const string PayTooHigh = "Pay of R7,500 or more";
    public const string MonthsUsed = "24 months used";
    public const string NotPaid = "Not paid this month";
    public const string Industry = "The business's industry can't claim ETI";
    public const string NotClaimed = "ETI isn't claimed";
    public const string EmployedBefore = "Employed before 1 October 2013";
    public const string Ended = "ETI has ended";
}

/// <summary>Works out the Employment Tax Incentive per employee and calendar month of pay dates, and the month's brought forward, calculated, utilised and carried forward amounts.</summary>
public static class ZaEti
{
    /// <param name="employerQualifies">False when the business can't or doesn't claim; the month still counts toward the employee's 24, as SARS counts months employed rather than months claimed.</param>
    public static ZaEtiResult ForMonth(ZaEtiEmployeeMonth month, ZaEtiRates rates, bool employerQualifies) =>
        Work(month, rates, employerQualifies ? null : ZaEtiReasons.NotClaimed);

    /// <summary>The employee's month from every line of a pay run that isn't a draft dated in it, voided runs and their reversals together so they cancel.</summary>
    /// <param name="extraLines">The lines of a run being approved, counted with the recorded ones.</param>
    public static ZaEtiEmployeeMonth MonthFor(
        CompanyData data, Employee employee, DateTime month, Func<DateTime, ZaPayrollRateTable?> editionFor, IReadOnlyList<PayRunLine>? extraLines = null)
    {
        DateTime first = FirstOf(month);
        Dictionary<DateTime, List<(PayRunLine Line, bool Standing)>> recorded = Recorded(data, employee.Id);

        int before = employee.Za?.Eti.MonthsBeforeArgo ?? 0;
        foreach (DateTime earlier in recorded.Keys.Where(m => m < first).Order())
        {
            ZaEtiRates earlierRates = RatesFor(editionFor, earlier);
            if (Work(Build(employee, earlier, recorded[earlier], before, earlierRates), earlierRates, null).Counts)
            {
                before++;
            }
        }

        IEnumerable<(PayRunLine Line, bool Standing)> lines = recorded.GetValueOrDefault(first, [])
            .Concat((extraLines ?? []).Where(l => l.EmployeeId == employee.Id && l.Za != null).Select(l => (Line: l, Standing: true)));
        return Build(employee, first, lines.ToList(), before, RatesFor(editionFor, first));
    }

    /// <summary>Every employee with a pay line in the month, in the order the company lists them.</summary>
    public static IReadOnlyList<ZaEtiEmployeeLine> ForCompanyMonth(
        CompanyData data, DateTime month, Func<DateTime, ZaPayrollRateTable?> editionFor, IReadOnlyList<PayRunLine>? extraLines = null)
    {
        DateTime first = FirstOf(month);
        HashSet<string> paid = LinesIn(data, first).Select(l => l.EmployeeId)
            .Concat((extraLines ?? []).Where(l => l.Za != null).Select(l => l.EmployeeId))
            .ToHashSet(StringComparer.Ordinal);
        if (paid.Count == 0)
        {
            return [];
        }

        ZaEtiRates rates = RatesFor(editionFor, first);
        string? employerReason = EmployerReason(data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup());
        return data.Employees
            .Where(e => paid.Contains(e.Id))
            .Select(e =>
            {
                ZaEtiEmployeeMonth employeeMonth = MonthFor(data, e, first, editionFor, extraLines);
                return new ZaEtiEmployeeLine(e, Work(employeeMonth, rates, employerReason), employeeMonth.Remuneration, employeeMonth.OrdinaryHours);
            })
            .ToList();
    }

    /// <summary>The month's figures for the EMP201; a submitted month keeps the figures its EMP201 declared, and March and September bring nothing forward because each starts a six-month reconciliation period.</summary>
    public static ZaEtiBalance Balance(CompanyData data, DateTime month, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        DateTime first = FirstOf(month);
        IReadOnlyList<ZaEtiEmployeeLine> byEmployee = ForCompanyMonth(data, first, editionFor);
        if (Submitted(data, first) is { } submitted)
        {
            return new ZaEtiBalance(first, submitted.BroughtForward, submitted.Calculated, submitted.Utilised, submitted.CarriedForward, byEmployee);
        }

        decimal broughtForward = BroughtForward(data, first, editionFor);
        decimal calculated = byEmployee.Sum(l => l.Result.Amount);
        decimal utilised = UtilisedOnLines(data, first);
        return new ZaEtiBalance(first, broughtForward, calculated, utilised, broughtForward + calculated - utilised, byEmployee);
    }

    /// <summary>The incentive the month's recorded pay runs took off PAYE, the negative employer amounts of their ETI lines turned positive.</summary>
    public static decimal UtilisedOnLines(CompanyData data, DateTime month) =>
        -LinesIn(data, FirstOf(month))
            .SelectMany(l => l.Za!.Statutory)
            .Where(s => s.Code == ZaStatutoryCodes.Eti)
            .Sum(s => s.Employer);

    private static ZaEtiResult Work(ZaEtiEmployeeMonth m, ZaEtiRates rates, string? employerReason)
    {
        DateTime end = MonthEnd(m.Month);
        string? reason =
            !m.Paid ? ZaEtiReasons.NotPaid
            : end > rates.EndsOn.Date ? ZaEtiReasons.Ended
            : m.AgeAtMonthEnd > rates.MaximumAge ? ZaEtiReasons.Over29
            : m.AgeAtMonthEnd < rates.MinimumAge ? ZaEtiReasons.Under18
            : !m.IdOrPermit ? ZaEtiReasons.NoId
            : m.Excluded ? (m.DomesticWorker ? ZaEtiReasons.DomesticWorker : ZaEtiReasons.Connected)
            : m.EmployedFrom.Date < rates.EmployedOnOrAfter.Date ? ZaEtiReasons.EmployedBefore
            : m.QualifyingMonthsBefore >= rates.MaximumMonths ? ZaEtiReasons.MonthsUsed
            : m.BelowMinimumWage ? ZaEtiReasons.BelowMinimumWage
            : null;
        if (reason != null)
        {
            return new ZaEtiResult(0m, false, 0, reason);
        }

        int number = m.QualifyingMonthsBefore + 1;
        bool partMonth = m.OrdinaryHours > 0m && m.OrdinaryHours < rates.FullHours;
        decimal monthly = partMonth ? m.Remuneration * rates.FullHours / m.OrdinaryHours : m.Remuneration;
        ZaEtiBand band = rates.TableAt(end).BandFor(monthly);
        decimal amount = (number <= rates.MaximumMonths / 2 ? band.FirstYear : band.SecondYear).Of(monthly);

        // The open-ended last band is the nil band for pay at or above the limit, and such a month is not a qualifying one.
        if (band.To is null && amount <= 0m)
        {
            return new ZaEtiResult(0m, false, 0, ZaEtiReasons.PayTooHigh);
        }

        if (employerReason != null)
        {
            return new ZaEtiResult(0m, true, number, employerReason);
        }

        decimal scaled = partMonth ? amount * m.OrdinaryHours / rates.FullHours : amount;
        return new ZaEtiResult(Math.Max(0m, Math.Round(scaled, 2, MidpointRounding.AwayFromZero)), true, number, null);
    }

    private static ZaEtiEmployeeMonth Build(Employee employee, DateTime month, List<(PayRunLine Line, bool Standing)> lines, int before, ZaEtiRates rates)
    {
        ZaEmployee za = employee.Za ?? new ZaEmployee();
        DateTime end = MonthEnd(month);
        decimal remuneration = lines.Sum(l => l.Line.Za!.Tax.Remuneration);
        decimal hours = lines.Sum(l => l.Line.Za!.OrdinaryHours);

        // A voided run's flag would outlast the void, since flags don't cancel the way amounts do, so only runs that still stand are read.
        bool below = lines.Any(l => l.Standing && l.Line.Za!.BelowMinimumWage) || BelowFloor(za.Minimum, remuneration, hours, end, rates);

        return new ZaEtiEmployeeMonth(
            month,
            AgeOn(za.DateOfBirth ?? ZaIdNumbers.BirthDate(za.IdNumber, end), end),
            HoldsIdOrPermit(za),
            za.Eti.Connected || za.Eti.DomesticWorker,
            (za.Eti.EmployedFrom ?? employee.StartDate ?? month).Date,
            remuneration > 0m,
            remuneration,
            hours,
            below,
            before,
            za.Eti.DomesticWorker);
    }

    // A South African recorded by their passport still holds the ID number stored beside it.
    private static bool HoldsIdOrPermit(ZaEmployee za) =>
        za.Identity is ZaIdentityKind.SaId or ZaIdentityKind.Refugee or ZaIdentityKind.AsylumSeeker
        || za.Identity == ZaIdentityKind.Passport && ZaCertificates.IsSouthAfricanPassport(za.PassportCountry) && ZaIdNumbers.IsValidIdNumber(za.IdNumber);

    // With no minimum wage set for the employee, the ETI Act's own floor applies, scaled down for a month of fewer hours.
    private static bool BelowFloor(ZaWageMeasure measure, decimal pay, decimal hours, DateTime end, ZaEtiRates rates)
    {
        if (measure.Kind != ZaWageMeasureKind.Own || measure.OwnHourly > 0m || pay <= 0m)
        {
            return false;
        }

        decimal share = hours > 0m && hours < rates.FullHours ? hours / rates.FullHours : 1m;
        return pay < rates.Floor.At(end) * share;
    }

    private static string? EmployerReason(ZaPayrollSetup setup) =>
        setup.Sic7Code is { } code && ZaSicCodes.NoEti.Contains(code.Trim()) ? ZaEtiReasons.Industry
        : !setup.ClaimEti ? ZaEtiReasons.NotClaimed
        : null;

    private static decimal BroughtForward(CompanyData data, DateTime first, Func<DateTime, ZaPayrollRateTable?> editionFor)
    {
        if (first.Month is 3 or 9)
        {
            return 0m;
        }

        DateTime previous = first.AddMonths(-1);
        if (Submitted(data, previous) is { } submitted)
        {
            return submitted.CarriedForward;
        }

        return BroughtForward(data, previous, editionFor)
               + ForCompanyMonth(data, previous, editionFor).Sum(l => l.Result.Amount)
               - UtilisedOnLines(data, previous);
    }

    private static ZaEtiMonth? Submitted(CompanyData data, DateTime first) =>
        data.ZaPayrollFilings?.EtiMonths.FirstOrDefault(m => FirstOf(m.Month) == first);

    private static IEnumerable<PayRunLine> LinesIn(CompanyData data, DateTime first) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && FirstOf(r.PayDate) == first)
            .SelectMany(r => r.Lines)
            .Where(l => l.Za != null);

    private static Dictionary<DateTime, List<(PayRunLine Line, bool Standing)>> Recorded(CompanyData data, string employeeId) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines
                .Where(l => l.EmployeeId == employeeId && l.Za != null)
                .Select(l => (Month: FirstOf(r.PayDate), Line: l, Standing: r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId))))
            .GroupBy(x => x.Month)
            .ToDictionary(g => g.Key, g => g.Select(x => (x.Line, x.Standing)).ToList());

    private static ZaEtiRates RatesFor(Func<DateTime, ZaPayrollRateTable?> editionFor, DateTime month)
    {
        DateTime end = MonthEnd(month);
        return editionFor(end)?.Eti
               ?? throw new ZaPayrollNotSupportedException($"Argo Books doesn't have the South African payroll rates for {end:yyyy-MM-dd}.");
    }

    private static int AgeOn(DateTime? born, DateTime day)
    {
        if (born is not { } birth)
        {
            return -1;
        }

        int age = day.Year - birth.Year;
        return birth.Date > day.AddYears(-age) ? age - 1 : age;
    }

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);

    private static DateTime MonthEnd(DateTime month) => FirstOf(month).AddMonths(1).AddDays(-1);
}
