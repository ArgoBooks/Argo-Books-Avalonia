using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;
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

    /// <summary>A month paid before Argo Books has no challan entered for its TDS.</summary>
    NoChallan,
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
        decimal beforeArgo = PaidBeforeArgo(data, start).Sum(m => m.Month.Gross);
        List<Taken> taken = TakenIn(data, taxYear, quarter);
        decimal tds = taken.Sum(t => t.Tax);
        decimal paid = Months(data, taken).Sum(m => m.PaidBy(today));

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
        return new IndiaSalaryTdsQuarter(taxYear, quarter, start, due, lines.Sum(l => l.GrossPay) + beforeArgo, tds, paid, state, filed, problems, late);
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

    /// <summary>The challans recorded for the month's salary TDS, the earliest paid first.</summary>
    public static List<IndiaSalaryTdsChallan> Challans(CompanyData data, DateTime month) =>
        (data.IndiaPayrollFilings?.SalaryTdsChallans ?? [])
            .Where(c => MonthOf(c.Month) == MonthOf(month))
            .Select((c, i) => (Challan: c, Order: i))
            .OrderBy(c => c.Challan.PaidOn ?? DateTime.MaxValue)
            .ThenBy(c => c.Order)
            .Select(c => c.Challan)
            .ToList();

    /// <summary>The month's latest challan, or null.</summary>
    public static IndiaSalaryTdsChallan? Challan(CompanyData data, DateTime month) => Challans(data, month).LastOrDefault();

    /// <summary>The month's challan entered on its own rather than recorded with a payment, or null.</summary>
    public static IndiaSalaryTdsChallan? EnteredChallan(CompanyData data, DateTime month) =>
        Challans(data, month).FirstOrDefault(c => string.IsNullOrEmpty(c.ExpenseId));

    /// <summary>The challan recorded with the payment, or the month's challan entered on its own for a payment recorded without one.</summary>
    public static IndiaSalaryTdsChallan? PaidWith(CompanyData data, DateTime month, string expenseId) =>
        Challans(data, month).FirstOrDefault(c => c.ExpenseId == expenseId) ?? EnteredChallan(data, month);

    /// <summary>The month's challan the challan form fills in: the first missing its BSR code or serial number, else the one entered on its own.</summary>
    public static IndiaSalaryTdsChallan? ChallanToFix(CompanyData data, DateTime month) =>
        Challans(data, month).FirstOrDefault(c => TdsText.Digits(c.BsrCode).Length == 0 || TdsText.Digits(c.ChallanNumber).Length == 0)
        ?? EnteredChallan(data, month);

    /// <summary>Records a challan that paid the month's salary TDS, with the BSR code and serial number the return quotes, in place of the one for the same payment.</summary>
    public static IndiaSalaryTdsChallan RecordChallan(CompanyData data, IndiaSalaryTdsChallan challan)
    {
        IndiaPayrollFilingRecords records = Records(data);
        DateTime month = MonthOf(challan.Month);
        records.SalaryTdsChallans.RemoveAll(c => SamePayment(c, month, challan.ExpenseId));
        IndiaSalaryTdsChallan saved = challan with
        {
            Month = month,
            BsrCode = TdsText.Digits(challan.BsrCode) is { Length: > 0 } bsr ? bsr : null,
            ChallanNumber = TdsText.Digits(challan.ChallanNumber) is { Length: > 0 } serial ? serial : null,
            ExpenseId = string.IsNullOrEmpty(challan.ExpenseId) ? null : challan.ExpenseId,
        };
        records.SalaryTdsChallans.Add(saved);
        return saved;
    }

    /// <summary>Takes away every challan recorded for the month.</summary>
    public static void RemoveChallan(CompanyData data, DateTime month)
    {
        data.IndiaPayrollFilings?.SalaryTdsChallans.RemoveAll(c => MonthOf(c.Month) == MonthOf(month));
        Tidy(data);
    }

    /// <summary>Takes away the challan, found by its month and the payment it was recorded with.</summary>
    public static void RemoveChallan(CompanyData data, IndiaSalaryTdsChallan challan)
    {
        data.IndiaPayrollFilings?.SalaryTdsChallans.RemoveAll(c => SamePayment(c, MonthOf(challan.Month), challan.ExpenseId));
        Tidy(data);
    }

    private static bool SamePayment(IndiaSalaryTdsChallan challan, DateTime month, string? expenseId) =>
        MonthOf(challan.Month) == month && string.Equals(challan.ExpenseId ?? "", expenseId ?? "", StringComparison.Ordinal);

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
            if (month.Unpaid > 0m || month.Challans.Any(c => c.Rows.Count > 0 && c.PaidOn == null))
            {
                problems.Add(new IndiaSalaryTdsProblem(month.BeforeArgo ? IndiaSalaryTdsIssue.NoChallan : IndiaSalaryTdsIssue.NotPaid, Month: month.Month));
                continue;
            }

            foreach (TakenChallan challan in month.Challans.Where(c => c.Rows.Count > 0))
            {
                if (TdsText.Digits(challan.Challan?.BsrCode).Length == 0)
                    problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoBsrCode, Month: month.Month));
                if (TdsText.Digits(challan.Challan?.ChallanNumber).Length == 0)
                    problems.Add(new IndiaSalaryTdsProblem(IndiaSalaryTdsIssue.NoChallanNumber, Month: month.Month));

                challans.Add(new TdsChallan
                {
                    Tax = challan.Tax,
                    Interest = challan.Challan?.Interest ?? 0m,
                    BsrCode = TdsText.Digits(challan.Challan?.BsrCode),
                    SerialNumber = TdsText.Digits(challan.Challan?.ChallanNumber),
                    PaidOn = DateOnly.FromDateTime(challan.PaidOn!.Value),
                    Deductees = challan.Rows.Select(Deductee).ToList(),
                });
            }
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

    /// <summary>One employee's salary and the tax taken from it in one month, as a deductee row reports it, with the expense that paid the tax over.</summary>
    private sealed record Taken(string EmployeeId, string Name, string? Pan, DateTime Month, DateTime PaidOn, decimal Amount, decimal Tax, string? PaidBy, bool BeforeArgo = false);

    /// <summary>One challan of a month: the tax it carries and the deductee rows that make it up.</summary>
    private sealed record TakenChallan(IndiaSalaryTdsChallan? Challan, DateTime? PaidOn, decimal Tax, IReadOnlyList<Taken> Rows);

    /// <summary>A month's taxed salaries shared out over its challans, with what no challan covers.</summary>
    private sealed record TakenMonth(DateTime Month, IReadOnlyList<TakenChallan> Challans, decimal Tax, decimal Unpaid, bool BeforeArgo)
    {
        /// <summary>The tax on challans paid by the day.</summary>
        public decimal PaidBy(DateTime day) => Challans.Where(c => c.PaidOn is { } on && on.Date <= day.Date).Sum(c => c.Rows.Sum(r => r.Tax));
    }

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
            .SelectMany(g => ByPayment(data, g.Key.EmployeeId, g.Key.Month, g.ToList()))
            .Concat(PaidBeforeArgo(data, start).Select(m => new Taken(m.Employee.Id, m.Employee.Name, Pan(m.Employee), MonthOf(m.Month.Month),
                MonthOf(m.Month.Month).AddMonths(1).AddDays(-1), m.Month.Gross, m.Month.Tds, null, BeforeArgo: true)))
            .Where(t => t.Tax > 0m)
            .OrderBy(t => t.Month)
            .ThenBy(t => t.Name, StringComparer.CurrentCulture)
            .ToList();
    }

    // Each payment's runs make their own row, so each challan reports the tax it carried; a reversal that would leave a row below nothing folds the month into one row.
    private static IEnumerable<Taken> ByPayment(CompanyData data, string employeeId, DateTime month, List<(PayRun Run, PayRunLine Line, List<IndiaStatutoryLine> Tds)> lines)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == employeeId);
        string? pan = Pan(employee);
        string name = employee?.Name ?? lines[0].Line.EmployeeName;

        Taken Row(List<(PayRun Run, PayRunLine Line, List<IndiaStatutoryLine> Tds)> rows, Expense? paidBy) => new(employeeId, name, pan, month,
            rows.Where(r => r.Run.VoidsPayRunId == null).Select(r => r.Run.PayDate.Date).DefaultIfEmpty(rows.Max(r => r.Run.PayDate.Date)).Max(),
            rows.Sum(r => r.Tds.Sum(s => s.Wages)), rows.Sum(r => r.Tds.Sum(s => s.Employee)), paidBy?.Id);

        var payments = lines.GroupBy(l => TdsPaidBy(data, l.Run))
            .OrderBy(g => g.Key?.Date ?? DateTime.MaxValue)
            .Select(g => (PaidBy: g.Key, Row: Row(g.ToList(), g.Key)))
            .ToList();
        return payments.Any(r => r.Row.Tax < 0m)
            ? [Row(lines, payments.FirstOrDefault(r => r.Row.Tax > 0m).PaidBy)]
            : payments.Select(r => r.Row);
    }

    private static string? Pan(Employee? employee) => employee?.India?.Pan is { } pan && IndianIds.IsPan(pan) ? IndianIds.Clean(pan) : null;

    /// <summary>The months of the quarter starting on the day that each employee was paid before Argo Books, as entered in the employee window.</summary>
    private static IEnumerable<(Employee Employee, IndiaEarlierMonth Month)> PaidBeforeArgo(CompanyData data, DateTime quarterStart) =>
        data.Employees.SelectMany(e => (e.India?.TaxYear(IndiaTaxYear.Label(quarterStart))?.PaidBeforeArgo ?? [])
            .Where(m => MonthOf(m.Month) >= quarterStart && MonthOf(m.Month) < quarterStart.AddMonths(3))
            .Select(m => (Employee: e, Month: m)));

    private static Expense? TdsPaidBy(CompanyData data, PayRun run) =>
        run.IndiaRemittanceExpenseIds?.GetValueOrDefault(IndiaStatutoryCodes.IncomeTax) is { Length: > 0 } id ? data.Expenses.FirstOrDefault(e => e.Id == id) : null;

    private static List<TakenMonth> Months(CompanyData data, List<Taken> taken) =>
        taken.GroupBy(t => t.Month)
            .OrderBy(g => g.Key)
            .Select(g => Month(data, g.Key, g.ToList()))
            .ToList();

    // Each challan recorded with a payment takes the rows of the runs it paid, up to what it paid, and a challan entered on its own takes the rest.
    private static TakenMonth Month(CompanyData data, DateTime month, List<Taken> rows)
    {
        decimal total = rows.Sum(r => r.Tax);
        var slots = new List<(IndiaSalaryTdsChallan? Challan, DateTime? PaidOn, decimal? Room)>();
        foreach (IndiaSalaryTdsChallan challan in Challans(data, month))
        {
            if (string.IsNullOrEmpty(challan.ExpenseId))
                slots.Add((challan, challan.PaidOn ?? RemittedOn(data, month), null));
            else if (data.Expenses.FirstOrDefault(e => e.Id == challan.ExpenseId) is { } expense)
                slots.Add((challan, challan.PaidOn ?? expense.Date.Date, challan.Amount > 0m ? challan.Amount : null));
        }

        if (slots.Count == 0 && RemittedOn(data, month) is { } remitted)
            slots.Add((null, remitted, null));

        decimal left = Math.Max(0m, total - slots.Sum(s => s.Room ?? 0m));
        int Slot(string? paidBy) =>
            slots.FindIndex(s => paidBy != null && s.Challan?.ExpenseId == paidBy) is var own and >= 0 ? own
            : slots.FindIndex(s => s.Room == null) is var open and >= 0 ? open
            : int.MaxValue;
        var queue = new Queue<Taken>(rows.OrderBy(r => Slot(r.PaidBy)).ThenBy(r => r.Name, StringComparer.CurrentCulture));
        Taken? part = null;
        var challans = new List<TakenChallan>();
        foreach ((IndiaSalaryTdsChallan? challan, DateTime? paidOn, decimal? room) in slots)
        {
            decimal space = room ?? left;
            if (room == null)
                left = 0m;
            var carried = new List<Taken>();
            while (space > 0m && (part ?? (queue.Count > 0 ? queue.Dequeue() : null)) is { } row)
            {
                part = null;
                if (row.Tax <= space)
                {
                    carried.Add(row);
                    space -= row.Tax;
                    continue;
                }

                // A row bigger than the challan's room splits, its salary shared in step with its tax.
                decimal amount = Math.Round(row.Amount * space / row.Tax, 2);
                carried.Add(row with { Amount = amount, Tax = space });
                part = row with { Amount = row.Amount - amount, Tax = row.Tax - space };
                space = 0m;
            }

            challans.Add(new TakenChallan(challan, paidOn, room ?? carried.Sum(r => r.Tax), carried));
        }

        return new TakenMonth(month, challans, total, (part?.Tax ?? 0m) + queue.Sum(r => r.Tax), rows.Any(r => r.BeforeArgo));
    }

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
