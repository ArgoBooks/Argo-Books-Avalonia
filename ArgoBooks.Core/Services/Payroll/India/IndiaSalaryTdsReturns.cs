using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Where a quarter's Form 138 statement stands.</summary>
public enum IndiaSalaryTdsReturnState
{
    /// <summary>The quarter hasn't ended.</summary>
    Open,

    /// <summary>No tax was taken from salaries in the quarter, so no statement is needed.</summary>
    NothingTaken,

    /// <summary>Protean hasn't published the file format the quarter's statement needs.</summary>
    WaitingForFormat,

    /// <summary>Something must be fixed before the file can be made.</summary>
    NotReady,

    Ready,

    Filed,
}

/// <summary>What stops a quarter's Form 138 file being made, or is worth knowing first.</summary>
public enum IndiaSalaryTdsIssue
{
    NoTan,
    NoCompanyPan,
    NoResponsiblePerson,

    /// <summary>An employee with tax taken has no PAN, so the statement reports them without one. Worth fixing, but it doesn't stop the file.</summary>
    EmployeeWithoutPan,

    /// <summary>A month's TDS isn't recorded as paid.</summary>
    NotPaid,
    NoBsrCode,
    NoChallanNumber,

    /// <summary>A rule of the file format, named by <see cref="IndiaSalaryTdsProblem.FileProblem"/>.</summary>
    FileFormat,
}

/// <summary>A problem with a quarter's Form 138, with the employee or month it is about.</summary>
public sealed record IndiaSalaryTdsProblem(IndiaSalaryTdsIssue Issue, string? Employee = null, DateTime? Month = null, TdsProblem? FileProblem = null)
{
    /// <summary>Whether it stops the file being made.</summary>
    public bool Blocks => Issue != IndiaSalaryTdsIssue.EmployeeWithoutPan;
}

/// <summary>A quarter's row on the Payroll filings window's Quarterly TDS tab.</summary>
/// <param name="SalaryPaid">Every employee's gross pay in the quarter, taxed or not.</param>
/// <param name="TdsTaken">The income tax taken from salaries paid in the quarter.</param>
/// <param name="TdsPaid">The part of it recorded as paid to the government.</param>
/// <param name="IsLate">Not filed, and its due date has passed.</param>
public sealed record IndiaSalaryTdsQuarter(
    int TaxYear, TdsQuarter Quarter, DateTime Start, DateTime Due, decimal SalaryPaid, decimal TdsTaken, decimal TdsPaid,
    IndiaSalaryTdsReturnState State, IndiaFiledPayrollReturn? Filed, IReadOnlyList<IndiaSalaryTdsProblem> Problems, bool IsLate);

/// <summary>The income tax an Indian company took from salaries, quarter by quarter, and the Form 138 statement that reports it.</summary>
public static class IndiaSalaryTdsReturns
{
    /// <summary>The section code for salary paid to employees who don't work for a government, from Annexure 2 of Protean's Form 138 format.</summary>
    public const string SalarySectionCode = "1002";

    /// <summary>The word the file takes in place of a PAN the employee hasn't given.</summary>
    public const string NoPan = "PANNOTAVBL";

    public static IndiaPayrollFilingRecords Records(CompanyData data) => data.IndiaPayrollFilings ??= new IndiaPayrollFilingRecords();

    /// <summary>Drops the records once nothing is left in them, so a company file without any stays as it was.</summary>
    public static void Tidy(CompanyData data)
    {
        if (data.IndiaPayrollFilings?.IsEmpty == true)
            data.IndiaPayrollFilings = null;
    }

    /// <summary>The day a quarter's statement is due under rule 219(4), which gives Form 138 the same dates as Form 140.</summary>
    public static DateTime Due(DateTime quarterStart) => IndiaTds.Form140Due(quarterStart);

    public static DateTime Start(int taxYear, TdsQuarter quarter) => new DateTime(taxYear, 4, 1).AddMonths(3 * ((int)quarter - 1));

    public static string Key(int taxYear, TdsQuarter quarter) => $"{taxYear}-Q{(int)quarter}";

    /// <summary>The four quarters of the tax year's Form 138.</summary>
    public static IReadOnlyList<IndiaSalaryTdsQuarter> Quarters(CompanyData data, int taxYear, DateTime today) =>
        Enum.GetValues<TdsQuarter>().Select(q => Quarter(data, taxYear, q, today)).ToList();

    public static IndiaSalaryTdsQuarter Quarter(CompanyData data, int taxYear, TdsQuarter quarter, DateTime today)
    {
        DateTime start = Start(taxYear, quarter);
        DateTime due = Due(start);
        List<PayRunLine> lines = LinesIn(data, start, start.AddMonths(3).AddDays(-1)).Select(p => p.Line).ToList();
        List<Taken> taken = TakenIn(data, taxYear, quarter);
        decimal tds = taken.Sum(t => t.Tax);
        decimal paid = Months(data, taken)
            .Where(m => m.PaidOn is { } on && on.Date <= today.Date)
            .Sum(m => m.Tax);

        IndiaFiledPayrollReturn? filed = Filed(data, taxYear, quarter);
        bool ended = today.Date >= start.AddMonths(3);
        bool supported = TdsStatementWriter.Supports(TdsForm.Form138, taxYear, quarter);
        IReadOnlyList<IndiaSalaryTdsProblem> problems = filed == null && ended && supported && tds > 0m
            ? Problems(data, taxYear, quarter, DateOnly.FromDateTime(today))
            : [];
        IndiaSalaryTdsReturnState state = filed != null ? IndiaSalaryTdsReturnState.Filed
            : !supported ? IndiaSalaryTdsReturnState.WaitingForFormat
            : !ended ? IndiaSalaryTdsReturnState.Open
            : tds == 0m ? IndiaSalaryTdsReturnState.NothingTaken
            : problems.Any(p => p.Blocks) ? IndiaSalaryTdsReturnState.NotReady
            : IndiaSalaryTdsReturnState.Ready;
        bool late = filed == null && tds > 0m && today.Date > due;
        return new IndiaSalaryTdsQuarter(taxYear, quarter, start, due, lines.Sum(l => l.GrossPay), tds, paid, state, filed, problems, late);
    }

    public static IndiaFiledPayrollReturn? Filed(CompanyData data, int taxYear, TdsQuarter quarter) =>
        data.IndiaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == IndiaPayrollReturnKind.Form138 && r.Key == Key(taxYear, quarter));

    /// <summary>Marks the quarter's statement as filed, replacing an earlier mark.</summary>
    public static IndiaFiledPayrollReturn MarkFiled(CompanyData data, int taxYear, TdsQuarter quarter, DateTime filedOn, string token)
    {
        IndiaPayrollFilingRecords records = Records(data);
        string key = Key(taxYear, quarter);
        records.Returns.RemoveAll(r => r.Kind == IndiaPayrollReturnKind.Form138 && r.Key == key);
        var filed = new IndiaFiledPayrollReturn { Kind = IndiaPayrollReturnKind.Form138, Key = key, FiledOn = filedOn.Date, Reference = TdsText.Digits(token) };
        records.Returns.Add(filed);
        return filed;
    }

    public static void UnmarkFiled(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        data.IndiaPayrollFilings?.Returns.RemoveAll(r => r.Kind == IndiaPayrollReturnKind.Form138 && r.Key == Key(taxYear, quarter));
        Tidy(data);
    }

    /// <summary>Whether a token number is the 15 digits the portal gives.</summary>
    public static bool IsToken(string? token) => SupplierTdsBook.IsToken(token);

    /// <summary>The challan recorded for the month's salary TDS, or null.</summary>
    public static IndiaSalaryTdsChallan? Challan(CompanyData data, DateTime month) =>
        data.IndiaPayrollFilings?.SalaryTdsChallans.FirstOrDefault(c => MonthOf(c.Month) == MonthOf(month));

    /// <summary>Records the challan that paid the month's salary TDS, with the BSR code and serial number the return quotes, replacing one recorded before.</summary>
    public static IndiaSalaryTdsChallan RecordChallan(CompanyData data, IndiaSalaryTdsChallan challan)
    {
        IndiaPayrollFilingRecords records = Records(data);
        DateTime month = MonthOf(challan.Month);
        records.SalaryTdsChallans.RemoveAll(c => MonthOf(c.Month) == month);
        IndiaSalaryTdsChallan saved = challan with
        {
            Month = month,
            BsrCode = TdsText.Digits(challan.BsrCode) is { Length: > 0 } bsr ? bsr : null,
            ChallanNumber = TdsText.Digits(challan.ChallanNumber) is { Length: > 0 } serial ? serial : null,
        };
        records.SalaryTdsChallans.Add(saved);
        return saved;
    }

    public static void RemoveChallan(CompanyData data, DateTime month)
    {
        data.IndiaPayrollFilings?.SalaryTdsChallans.RemoveAll(c => MonthOf(c.Month) == MonthOf(month));
        Tidy(data);
    }

    /// <summary>Everything to fix or know before making the quarter's file, the problems the file's own checks find included once the rest are fixed.</summary>
    public static IReadOnlyList<IndiaSalaryTdsProblem> Problems(CompanyData data, int taxYear, TdsQuarter quarter, DateOnly createdOn)
    {
        (TdsStatement? statement, IReadOnlyList<IndiaSalaryTdsProblem> problems) = Build(data, taxYear, quarter);
        if (statement == null || problems.Any(p => p.Blocks))
            return problems;

        var list = problems.ToList();
        list.AddRange(TdsStatementWriter.Check(statement, createdOn)
            .Select(p => p.Kind)
            .Distinct()
            .Select(kind => new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.FileFormat, FileProblem: kind)));
        return list;
    }

    /// <summary>The quarter's Form 138 statement, or null with the problems that stop it being built.</summary>
    /// <remarks>Each month's tax goes on its own challan, and each employee taxed that month is one deductee row at section 1002.</remarks>
    public static (TdsStatement? Statement, IReadOnlyList<IndiaSalaryTdsProblem> Problems) Build(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        CompanyInfo company = data.Settings.Company;
        CompanyIndia? india = company.India;
        var problems = new List<IndiaSalaryTdsProblem>();
        if (!IndianIds.IsTan(india?.Tan))
            problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoTan));
        if (!IndianIds.IsPan(india?.Pan))
            problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoCompanyPan));
        TdsResponsibleDetails? responsible = SupplierTdsBook.Responsible(data);
        if (responsible == null || string.IsNullOrWhiteSpace(responsible.Name) || string.IsNullOrWhiteSpace(responsible.Designation) || !IndianIds.IsPan(responsible.Pan))
            problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoResponsiblePerson));

        List<Taken> taken = TakenIn(data, taxYear, quarter);
        foreach (string name in taken.Where(t => t.Pan == null).Select(t => t.Name).Distinct())
            problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.EmployeeWithoutPan, Employee: name));

        var challans = new List<TdsChallan>();
        foreach (TakenMonth month in Months(data, taken))
        {
            if (month.PaidOn == null)
            {
                problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NotPaid, Month: month.Month));
                continue;
            }

            if (TdsText.Digits(month.Challan?.BsrCode).Length == 0)
                problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoBsrCode, Month: month.Month));
            if (TdsText.Digits(month.Challan?.ChallanNumber).Length == 0)
                problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoChallanNumber, Month: month.Month));

            challans.Add(new TdsChallan
            {
                Tax = month.Tax,
                Interest = month.Challan?.Interest ?? 0m,
                BsrCode = TdsText.Digits(month.Challan?.BsrCode),
                SerialNumber = TdsText.Digits(month.Challan?.ChallanNumber),
                PaidOn = DateOnly.FromDateTime(month.PaidOn.Value),
                Deductees = month.Rows.Select(Deductee).ToList(),
            });
        }

        if (problems.Any(p => p.Blocks))
            return (null, problems);

        string? previous = data.IndiaPayrollFilings?.Returns
            .Where(r => r.Kind == IndiaPayrollReturnKind.Form138 && Order(r.Key) is { } order && order < taxYear * 10 + (int)quarter)
            .OrderByDescending(r => Order(r.Key))
            .FirstOrDefault()?.Reference;
        TdsAddress address = TdsAddress.From(company.Address, company.City, company.ProvinceState, company.PostalCode);
        var statement = new TdsStatement
        {
            Form = TdsForm.Form138,
            TaxYear = taxYear,
            Quarter = quarter,
            Deductor = new TdsDeductor
            {
                Tan = IndianIds.Clean(india!.Tan),
                Pan = IndianIds.Clean(india.Pan),
                Name = company.Name,
                Address = address,
                Email = company.Email,
                Phone = company.Phone ?? string.Empty,
                Type = SupplierTdsBook.DeductorType(company.BusinessType),
                Gstin = IndiaCompany.Gstin(data),
            },
            ResponsiblePerson = new TdsResponsiblePerson
            {
                Name = responsible!.Name,
                Designation = responsible.Designation,
                Pan = IndianIds.Clean(responsible.Pan),
                Address = address,
                Email = company.Email,
                Phone = company.Phone ?? string.Empty,
            },
            PreviousToken = string.IsNullOrEmpty(previous) ? null : previous,
            Challans = challans,
        };
        return (statement, problems);
    }

    /// <summary>One employee's salary and the tax taken from it in one month, as a deductee row reports it.</summary>
    private sealed record Taken(string EmployeeId, string Name, string? Pan, DateTime Month, DateTime PaidOn, decimal Amount, decimal Tax);

    /// <summary>A month's taxed salaries, the tax they came to, and the challan and day it was paid.</summary>
    private sealed record TakenMonth(DateTime Month, IReadOnlyList<Taken> Rows, decimal Tax, DateTime? PaidOn, IndiaSalaryTdsChallan? Challan);

    private static TdsDeductee Deductee(Taken row) => new()
    {
        Pan = row.Pan ?? NoPan,
        Name = row.Name,
        SectionCode = SalarySectionCode,
        PaidOn = DateOnly.FromDateTime(row.PaidOn),
        DeductedOn = DateOnly.FromDateTime(row.PaidOn),
        Amount = row.Amount,
        Tax = row.Tax,
        // An employee without a PAN has tax taken at 20% or more, which remark C reports.
        Remark = row.Pan == null ? 'C' : null,
    };

    /// <summary>Each employee's taxed salary by month in the quarter, from approved pay runs and the reversals that cancel voided ones.</summary>
    private static List<Taken> TakenIn(CompanyData data, int taxYear, TdsQuarter quarter)
    {
        DateTime start = Start(taxYear, quarter);
        return LinesIn(data, start, start.AddMonths(3).AddDays(-1))
            .Select(p => (p.Run, p.Line, Tds: (p.Line.India?.Statutory ?? []).Where(s => s.Code == IndiaStatutoryCodes.Tds).ToList()))
            .Where(p => p.Tds.Count > 0)
            .GroupBy(p => (p.Line.EmployeeId, Month: MonthOf(p.Run.PayDate)))
            .Select(g =>
            {
                decimal tax = g.Sum(p => p.Tds.Sum(s => s.Employee));
                decimal amount = g.Sum(p => p.Tds.Sum(s => s.Wages));
                Employee? employee = data.Employees.FirstOrDefault(e => e.Id == g.Key.EmployeeId);
                string? pan = employee?.India?.Pan is { } p && IndianIds.IsPan(p) ? IndianIds.Clean(p) : null;
                return new Taken(g.Key.EmployeeId, employee?.Name ?? g.First().Line.EmployeeName, pan, g.Key.Month,
                    g.Where(p => p.Run.VoidsPayRunId == null).Select(p => p.Run.PayDate.Date).DefaultIfEmpty(g.Max(p => p.Run.PayDate.Date)).Max(), amount, tax);
            })
            .Where(t => t.Tax > 0m)
            .OrderBy(t => t.Month)
            .ThenBy(t => t.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    private static List<TakenMonth> Months(CompanyData data, List<Taken> taken) =>
        taken.GroupBy(t => t.Month)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                IndiaSalaryTdsChallan? challan = Challan(data, g.Key);
                return new TakenMonth(g.Key, g.ToList(), g.Sum(t => t.Tax), challan?.PaidOn ?? RemittedOn(data, g.Key), challan);
            })
            .ToList();

    /// <summary>The day the month's salary TDS was recorded as paid with the pay runs' payments: the latest among its runs, or null while any run's TDS is unpaid.</summary>
    public static DateTime? RemittedOn(CompanyData data, DateTime month)
    {
        DateTime? latest = null;
        month = MonthOf(month);
        foreach (PayRun run in data.PayRuns.Where(r => r.Status != PayRunStatus.Draft && MonthOf(r.PayDate) == month
                                                       && r.Lines.Any(l => (l.India?.Statutory ?? []).Any(s => s.Code == IndiaStatutoryCodes.Tds && s.Employee != 0m))))
        {
            // A voided run and the reversal that cancels it need no payment of their own.
            if (run.Status == PayRunStatus.Void || run.VoidsPayRunId != null)
                continue;
            if (run.IndiaRemittanceExpenseIds?.GetValueOrDefault(IndiaStatutoryCodes.IncomeTax) is not { Length: > 0 } id
                || data.Expenses.FirstOrDefault(e => e.Id == id) is not { } expense)
                return null;
            if (latest == null || expense.Date.Date > latest)
                latest = expense.Date.Date;
        }

        return latest;
    }

    /// <summary>The India lines of approved pay runs, the voided ones and their reversals included so they cancel, paid between the dates.</summary>
    public static IEnumerable<(PayRun Run, PayRunLine Line)> LinesIn(CompanyData data, DateTime from, DateTime to) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= from.Date && r.PayDate.Date <= to.Date)
            .SelectMany(r => r.Lines.Where(l => l.India != null).Select(l => (Run: r, Line: l)));

    private static int? Order(string key)
    {
        string[] parts = key.Split("-Q");
        return parts.Length == 2 && int.TryParse(parts[0], out int year) && int.TryParse(parts[1], out int q) ? year * 10 + q : null;
    }

    private static DateTime MonthOf(DateTime date) => new(date.Year, date.Month, 1);
}
