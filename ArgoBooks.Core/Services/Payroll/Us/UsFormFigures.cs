using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>One state's figures in W-2 boxes 15 to 17.</summary>
public sealed record UsW2State(string State, string EmployerStateId, decimal Wages, decimal Tax);

/// <summary>One locality's figures in W-2 boxes 18 to 20, kept apart by the area's code since two areas can share a name, and printed beside its state.</summary>
public sealed record UsW2Local(string Name, decimal Wages, decimal Tax, string AreaId = "", string State = "");

/// <summary>One employee's W-2 for a year.</summary>
public sealed record UsW2(
    Employee Employee,
    decimal Box1,
    decimal Box2,
    decimal Box3,
    decimal Box4,
    decimal Box5,
    decimal Box6,
    IReadOnlyList<(string Code, decimal Amount)> Box12,
    bool StatutoryEmployee,
    bool RetirementPlan,
    IReadOnlyList<UsW2State> States,
    IReadOnlyList<UsW2Local> Locals)
{
    public int Year { get; init; }

    /// <summary>Box 7: the tips counted for Social Security, which with box 3 stops at the wage base.</summary>
    public decimal Box7 { get; init; }

    /// <summary>Box 14b: the Treasury tipped occupation code, set only when the employee reported tips.</summary>
    public string? TippedOccupationCode { get; init; }

    /// <summary>Box 14a: the state taxes withheld from pay that the states ask to see there, each with its label.</summary>
    public IReadOnlyList<(string Label, decimal Amount)> Box14 { get; init; } = [];
}

/// <summary>An employee's W-2 as it was filed and as the pay runs give it now.</summary>
public sealed record UsW2Correction(UsW2 Previous, UsW2 Correct)
{
    /// <summary>The SSN the filed W-2 reported, or null for a filing kept before the app kept it.</summary>
    public string? ReportedSsn { get; init; }

    /// <summary>The name the filed W-2 reported, or null for a filing kept before the app kept it.</summary>
    public string? ReportedName { get; init; }

    /// <summary>Whether the employee's SSN differs from the one the filed W-2 reported.</summary>
    public bool SsnChanged => ReportedSsn != null && Efw2.Efw2Fields.DigitsOf(ReportedSsn) != Efw2.Efw2Fields.DigitsOf(Correct.Employee.Us?.Ssn);

    /// <summary>Whether the employee's name, as the SSA's name fields hold it, differs from the one the filed W-2 reported.</summary>
    public bool NameChanged => ReportedName != null && !Efw2.Efw2Name.Same(ReportedName, Correct.Employee.Name);
}

/// <summary>One line of a US payroll form: its line number or key, what it is, and the figure.</summary>
public sealed record UsFormLine(string Line, string Label, decimal Amount);

/// <summary>The W-2, 941, 944, 940, state and local figures from approved pay runs and "Earlier this year", at the rates of the edition covering each form's period, and what changed since filing.</summary>
public static class UsFormFigures
{
    private const string TippedEmployeesLine = "withholding tipped employees";
    private const string Federal = "federal";
    private const string SocialSecurity = "social-security";
    private const string Medicare = "medicare";
    private const string Futa = "futa";
    private const string StatePrefix = "state:";
    private const string UnemploymentPrefix = "sui:";
    private const string LocalPrefix = "local:";
    private const string ProgramPrefix = "program:";
    private const string Box14Prefix = "14a ";
    private const string Box14bPrefix = "14b ";
    private const string Box13Prefix = "13 ";
    private const string StatutoryBox = Box13Prefix + "statutory";
    private const string RetirementBox = Box13Prefix + "retirement";
    private const string IrsAgencyId = "irs";
    private const char W2BoxSeparator = '|';
    private const string ScheduleAPrefix = "A ";
    private const string ScheduleBPrefix = "B ";
    private const string ScheduleBDate = "yyyy-MM-dd";
    private const string Form945APrefix = "945-A ";
    private const string WagesSuffix = " wages";
    private const string OregonTransitArea = "OR-STT";

    /// <summary>Where a local tax goes on the W-2: its own locality row, the state's box 17, or box 14.</summary>
    private enum W2Place { Local, StateTax, Box14 }

    /// <summary>Pay counted on a form: one pay run line, or an employee's "Earlier this year" amounts.</summary>
    private sealed record Piece(
        string EmployeeId,
        string EmployeeName,
        DateTime Date,
        decimal Gross,
        IReadOnlyList<UsTaxLine> Taxes,
        IReadOnlyList<UsDeductionLine> Deductions,
        decimal EmployerHsa,
        decimal OvertimePay,
        PayRun? Run,
        decimal FutaSubject,
        string State,
        decimal UnemploymentSubject,
        decimal TaxedTips = 0m,
        decimal UntaxedTips = 0m)
    {
        public int Quarter => QuarterOf(Date);

        public decimal Wages(string code) => Taxes.Where(t => t.Code == code).Sum(t => t.TaxableWages);

        public decimal TipWages(string code) => Taxes.Where(t => t.Code == code).Sum(t => t.TipWages);

        public decimal Withheld(string code) => Taxes.Where(t => t.Code == code).Sum(t => t.Employee);

        /// <summary>The employee's share of the pay's own tax, whether withheld, carried to a later pay or dropped, leaving out what it collected for earlier pays.</summary>
        public decimal Charged(string code) => Taxes.Where(t => t.Code == code)
            .Sum(t => t.Employee - t.CollectedForEarlier + t.TipShortfall + (code == Medicare ? t.Uncollected : 0m));

        /// <summary>The Social Security and Medicare on tips this pay gave up for good, which 941 line 9 takes off; a pay run's write-offs are dated by the shortfall they end instead.</summary>
        public decimal TipTaxDropped => (Run == null ? Taxes.Where(t => t.Code is SocialSecurity or Medicare).Sum(t => t.WrittenOff) : 0m)
                                        + Taxes.Where(t => t.Code == Medicare).Sum(t => t.Uncollected);

        public decimal EmployerTax(string code) => Taxes.Where(t => t.Code == code).Sum(t => t.Employer);

        public decimal StateWithheld(string state) => Taxes.Where(t => IsStateTax(t.Code, state)).Sum(t => t.Employee);

        public decimal StateWagesFor(string state) => StateWages(Taxes.Where(t => IsStateTax(t.Code, state)));

        /// <summary>Wages for federal income tax; an employee exempt on their W-4 has no federal line, so their pre-tax deductions come off gross instead.</summary>
        public decimal IncomeWages => Taxes.Any(t => t.Code == Federal)
            ? Wages(Federal)
            : Gross - Deductions.Sum(d => d.Amount);
    }

    #region W-2

    /// <summary>A W-2 for every employee paid in <paramref name="year"/>, by name.</summary>
    public static IReadOnlyList<UsW2> W2s(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var setup = data.Settings.Company.UsPayroll;
        var areas = Areas(rates, year);
        var w2s = new List<UsW2>();
        var lapses = TipLapses(data, year).ToLookup(l => l.EmployeeId, StringComparer.Ordinal);

        foreach (var group in Pieces(data, year, rates).GroupBy(p => p.EmployeeId))
        {
            var pieces = group.ToList();
            if (pieces.Sum(p => p.Gross) == 0m)
                continue;

            var employee = data.Employees.FirstOrDefault(e => e.Id == group.Key)
                           ?? new Employee { Id = group.Key, Name = pieces[0].EmployeeName };
            var taxes = pieces.SelectMany(p => p.Taxes).ToList();
            var deductions = pieces.SelectMany(p => p.Deductions).ToList();

            decimal Wages(string code) => taxes.Where(t => t.Code == code).Sum(t => t.TaxableWages);
            decimal Withheld(string code) => taxes.Where(t => t.Code == code).Sum(t => t.Employee);
            decimal Deducted(UsDeductionKind kind) => deductions.Where(d => d.Kind == kind).Sum(d => d.Amount);

            // Codes A and B are what no pay collected, so a collection that matches no open shortfall, such as one for a voided run, counts for nothing.
            decimal NeverCollected(string code) => Math.Max(0m,
                pieces.Where(p => p.Run == null).SelectMany(p => p.Taxes).Where(t => t.Code == code).Sum(t => t.TipShortfall - t.CollectedForEarlier)
                + lapses[group.Key].Where(l => l.Part.Code == code).Sum(l => l.Part.Amount));

            var tipsReported = pieces.Sum(p => p.TaxedTips);
            var socialSecurityTips = pieces.Sum(p => p.TipWages(SocialSecurity));

            List<(string Code, decimal Amount)> box12 =
            [
                ("A", NeverCollected(SocialSecurity)),
                ("B", NeverCollected(Medicare)),
                ("D", Deducted(UsDeductionKind.Traditional401k)),
                ("S", Deducted(UsDeductionKind.SimpleIra)),
                ("TP", tipsReported),
                // Overtime is paid at time and a half, so the qualified premium is the half: a third of overtime pay.
                ("TT", Round(pieces.Sum(p => p.OvertimePay) / 3m)),
                ("W", Deducted(UsDeductionKind.Hsa) + pieces.Sum(p => p.EmployerHsa)),
            ];

            var localTaxes = taxes
                .Where(t => t.Code.StartsWith(LocalPrefix, StringComparison.Ordinal))
                .ToLookup(t => LocalPlace(t.Code[LocalPrefix.Length..]));

            var states = taxes
                .Where(t => t.Code.StartsWith(StatePrefix, StringComparison.Ordinal))
                .Concat(localTaxes[W2Place.StateTax])
                .GroupBy(t => t.Code.StartsWith(StatePrefix, StringComparison.Ordinal)
                    ? t.Code[StatePrefix.Length..]
                    : AreaState(t.Code[LocalPrefix.Length..]))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new UsW2State(g.Key, StateAccount(setup, g.Key), StateWages(g), g.Sum(t => t.Employee)))
                .ToList();

            var locals = localTaxes[W2Place.Local]
                .GroupBy(t => t.Code[LocalPrefix.Length..])
                .Where(g => !EmployerOnly(g))
                .Select(g => new UsW2Local(LocalityLabel(g.Key, AreaName(LocalPrefix + g.Key, g, areas)), g.Sum(t => t.TaxableWages),
                    g.Sum(t => t.Employee), g.Key, AreaState(g.Key)))
                .OrderBy(l => l.Name, StringComparer.Ordinal)
                .ThenBy(l => l.AreaId, StringComparer.Ordinal)
                .ToList();

            var box14 = taxes
                .Where(t => t.Code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal) || t.Code.StartsWith(ProgramPrefix, StringComparison.Ordinal))
                .Concat(localTaxes[W2Place.Box14])
                .GroupBy(t => Box14Label(t.Code))
                .Select(g => (Label: g.Key, Amount: g.Sum(t => t.Employee)))
                .Where(b => b.Amount != 0m)
                .OrderBy(b => b.Label, StringComparer.Ordinal)
                .ToList();

            w2s.Add(new UsW2(
                employee,
                pieces.Sum(p => p.IncomeWages),
                Withheld(Federal),
                Wages(SocialSecurity) - socialSecurityTips,
                Withheld(SocialSecurity),
                Wages(Medicare),
                Withheld(Medicare),
                box12.Where(c => c.Amount != 0m).ToList(),
                employee.Us?.StatutoryEmployee == true,
                CoveredByPlan(employee, box12),
                states,
                locals)
            {
                Year = year,
                Box7 = socialSecurityTips,
                TippedOccupationCode = tipsReported > 0m ? OccupationCode(employee) : null,
                Box14 = box14,
            });
        }

        return w2s.OrderBy(w => w.Employee.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Every W-2 box as a line, keyed by employee and box, so a filed set can be compared later and a W-2c can show what was reported.</summary>
    public static IReadOnlyList<UsFormLine> W2Lines(IReadOnlyList<UsW2> w2s)
    {
        ArgumentNullException.ThrowIfNull(w2s);

        var lines = new List<UsFormLine>();
        foreach (var w2 in w2s)
        {
            void Add(string box, decimal amount) =>
                lines.Add(new UsFormLine($"{w2.Employee.Id}{W2BoxSeparator}{box}", w2.Employee.Name, amount));

            Add("1", w2.Box1);
            Add("2", w2.Box2);
            Add("3", w2.Box3);
            Add("4", w2.Box4);
            Add("5", w2.Box5);
            Add("6", w2.Box6);
            if (w2.Box7 != 0m)
                Add("7", w2.Box7);
            Add(StatutoryBox, w2.StatutoryEmployee ? 1m : 0m);
            Add(RetirementBox, w2.RetirementPlan ? 1m : 0m);
            foreach (var (code, amount) in w2.Box12)
                Add($"12 {code}", amount);
            foreach (var (label, amount) in w2.Box14)
                Add($"{Box14Prefix}{label}", amount);
            if (w2.TippedOccupationCode is { } code14b)
                Add($"{Box14bPrefix}{code14b}", 1m);
            foreach (var state in w2.States)
            {
                Add($"16 {state.State}", state.Wages);
                Add($"17 {state.State}", state.Tax);
            }
            foreach (var local in w2.Locals)
            {
                Add($"18 {LocalKey(local)}", local.Wages);
                Add($"19 {LocalKey(local)}", local.Tax);
            }
        }

        return lines;
    }

    /// <summary>The box a <see cref="W2Lines"/> line is for, such as "1" or "12 D".</summary>
    public static string BoxOf(UsFormLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return BoxOf(line.Line);
    }

    /// <summary>Per employee, the Social Security and Medicare short on tips that no pay collected or wrote off, which nothing carries past 31 December.</summary>
    public static IReadOnlyDictionary<string, (decimal SocialSecurity, decimal Medicare)> YearEndTipWriteOffs(CompanyData data, int year)
    {
        ArgumentNullException.ThrowIfNull(data);

        decimal Open(IEnumerable<UsTaxLine> taxes, string code) =>
            taxes.Where(t => t.Code == code).Sum(t => t.TipShortfall - t.CollectedForEarlier - t.WrittenOff);

        return data.PayRuns
            .Where(r => Counts(r) && r.PayDate.Year == year)
            .SelectMany(r => r.Lines.Where(l => l.Us != null))
            .GroupBy(l => l.EmployeeId, StringComparer.Ordinal)
            .Select(g => (Id: g.Key, Taxes: g.SelectMany(l => l.Us!.Taxes).ToList()))
            .Select(e => (e.Id, Open: (Open(e.Taxes, SocialSecurity), Open(e.Taxes, Medicare))))
            .Where(e => e.Open != (0m, 0m))
            .ToDictionary(e => e.Id, e => e.Open, StringComparer.Ordinal);
    }

    /// <summary>A correction for each employee whose filed W-2 differs from today's figures, by name; an employee with no filed W-2 needs an original W-2 instead.</summary>
    public static IReadOnlyList<UsW2Correction> W2Corrections(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (FindFiled(data, UsFormKind.W2, year, null, null) is not { } filed)
            return [];

        var current = W2s(data, year, rates);
        var setup = data.Settings.Company.UsPayroll;
        var areas = Areas(rates, year);
        var corrections = new List<UsW2Correction>();

        foreach (var employeeId in filed.Figures.Keys.Select(EmployeeOf).Distinct(StringComparer.Ordinal))
        {
            var correct = current.FirstOrDefault(w => w.Employee.Id == employeeId);
            var employee = correct?.Employee
                           ?? data.Employees.FirstOrDefault(e => e.Id == employeeId)
                           ?? new Employee { Id = employeeId, Name = employeeId };

            var was = filed.Figures
                .Where(f => EmployeeOf(f.Key) == employeeId)
                .ToDictionary(f => BoxOf(f.Key), f => f.Value, StringComparer.Ordinal);
            var now = correct == null
                ? new Dictionary<string, decimal>(StringComparer.Ordinal)
                : W2Lines([correct]).ToDictionary(l => BoxOf(l.Line), l => l.Amount, StringComparer.Ordinal);

            var reported = filed.W2Employees?.GetValueOrDefault(employeeId);
            var correction = new UsW2Correction(EmptyW2(employee, year), correct ?? EmptyW2(employee, year))
            {
                ReportedSsn = reported?.Ssn,
                ReportedName = reported?.Name,
            };

            if (!correction.SsnChanged && !correction.NameChanged
                && was.Keys.Union(now.Keys).Where(box => !Unkept(was, box)).All(box => was.GetValueOrDefault(box) == now.GetValueOrDefault(box)))
                continue;

            string LocalName(string areaId) =>
                correct?.Locals.FirstOrDefault(l => l.AreaId == areaId)?.Name ?? LocalityLabel(areaId, areas.Find(areaId)?.Name ?? areaId);

            corrections.Add(correction with { Previous = FiledW2(employee, year, was, setup, LocalName) });
        }

        return corrections.OrderBy(c => c.Correct.Employee.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The W-2 lines to keep as filed once <paramref name="corrections"/> go in: those employees' figures now, and everyone else's as they were filed.</summary>
    public static IReadOnlyList<UsFormLine> W2LinesAfterCorrections(CompanyData data, int year, IReadOnlyList<UsW2Correction> corrections)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(corrections);

        return FiledLinesWith(data, year, corrections.Select(c => c.Correct).ToList());
    }

    /// <summary>Keeps the W-2s as filed once <paramref name="corrections"/> go to the SSA, with those employees' SSNs and names as the correction reported them.</summary>
    public static UsFiledForm MarkCorrectionsSent(CompanyData data, int year, IReadOnlyList<UsW2Correction> corrections)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(corrections);

        return MarkFiled(data, UsFormKind.W2, year, null, null, W2LinesAfterCorrections(data, year, corrections),
            corrections.Select(c => c.Correct.Employee.Id).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The year's W-2s for employees with no W-2 filed yet, such as a late hire paid after the others were sent; all of them before any is filed.</summary>
    public static IReadOnlyList<UsW2> UnsentW2s(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var w2s = W2s(data, year, rates);
        if (FindFiled(data, UsFormKind.W2, year, null, null) is not { } filed)
            return w2s;

        var sent = filed.Figures.Keys.Select(EmployeeOf).ToHashSet(StringComparer.Ordinal);
        return w2s.Where(w => !sent.Contains(w.Employee.Id)).ToList();
    }

    /// <summary>The W-2 lines to keep as filed once <paramref name="sent"/> go to the SSA: theirs as they stand, and everyone else's as they were filed.</summary>
    public static IReadOnlyList<UsFormLine> W2LinesAfterSending(CompanyData data, int year, IReadOnlyList<UsW2> sent)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(sent);

        return FiledLinesWith(data, year, sent);
    }

    /// <summary>Keeps the W-2s as filed once <paramref name="sent"/> go to the SSA, with which employees the file held so it can be taken back.</summary>
    public static UsFiledForm MarkSentToSsa(CompanyData data, int year, IReadOnlyList<UsW2> sent)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(sent);

        var before = FindFiled(data, UsFormKind.W2, year, null, null);
        var filed = MarkFiled(data, UsFormKind.W2, year, null, null, W2LinesAfterSending(data, year, sent),
            sent.Select(w => w.Employee.Id).ToHashSet(StringComparer.Ordinal));
        filed.SsaFileEmployeeIds = sent.Select(w => w.Employee.Id).ToList();
        filed.FiledBeforeSsaFile = before?.FiledAt;
        return filed;
    }

    /// <summary>Whether the year's W-2s were last filed by an SSA file, with no correction or other filing since, so it can still be taken back.</summary>
    public static bool CanTakeBackSsaFile(CompanyData data, int year)
    {
        ArgumentNullException.ThrowIfNull(data);

        return FindFiled(data, UsFormKind.W2, year, null, null)?.SsaFileEmployeeIds != null;
    }

    /// <summary>Takes back the last SSA file, as EFW2 section 1.3 has a file the SSA returns sent again whole: its employees' W-2s count as unsent, and the filing is as it was before.</summary>
    public static void TakeBackSsaFile(CompanyData data, int year)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (FindFiled(data, UsFormKind.W2, year, null, null) is not { SsaFileEmployeeIds: { } held } filed)
            return;

        var heldIds = held.ToHashSet(StringComparer.Ordinal);
        var remaining = filed.Figures
            .Where(f => !heldIds.Contains(EmployeeOf(f.Key)))
            .ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);

        data.UsFiledForms!.Remove(filed);
        if (remaining.Count > 0)
        {
            data.UsFiledForms.Add(new UsFiledForm
            {
                Id = filed.Id,
                Form = filed.Form,
                Year = filed.Year,
                FiledAt = filed.FiledBeforeSsaFile ?? filed.FiledAt,
                Figures = remaining,
                W2Employees = filed.W2Employees?
                    .Where(e => !heldIds.Contains(e.Key))
                    .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal) is { Count: > 0 } kept ? kept : null,
            });
        }

        // A company that never filed a US form keeps no list, as before the first filing.
        if (data.UsFiledForms.Count == 0)
            data.UsFiledForms = null;
    }

    private static List<UsFormLine> FiledLinesWith(CompanyData data, int year, IReadOnlyList<UsW2> now)
    {
        var replaced = now.Select(w => w.Employee.Id).ToHashSet(StringComparer.Ordinal);
        var lines = new List<UsFormLine>();

        if (FindFiled(data, UsFormKind.W2, year, null, null) is { } filed)
        {
            foreach (var (key, amount) in filed.Figures.Where(f => !replaced.Contains(EmployeeOf(f.Key))))
            {
                var employeeId = EmployeeOf(key);
                lines.Add(new UsFormLine(key, data.Employees.FirstOrDefault(e => e.Id == employeeId)?.Name ?? employeeId, amount));
            }
        }

        lines.AddRange(W2Lines(now));
        return lines;
    }

    private static string EmployeeOf(string key)
    {
        var at = key.IndexOf(W2BoxSeparator);
        return at < 0 ? key : key[..at];
    }

    private static string BoxOf(string key)
    {
        var at = key.IndexOf(W2BoxSeparator);
        return at < 0 ? key : key[(at + 1)..];
    }

    /// <summary>A W-2 rebuilt from the boxes kept when it was filed, which is what a W-2c reports as previously reported.</summary>
    private static UsW2 FiledW2(Employee employee, int year, Dictionary<string, decimal> boxes, UsPayrollSetup? setup,
        Func<string, string> localName)
    {
        decimal Box(string box) => boxes.GetValueOrDefault(box);

        IEnumerable<string> Named(string prefix) => boxes.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
            .Select(k => k[prefix.Length..]);

        string[] codeOrder = ["A", "B", "D", "S", "TP", "TT", "W"];
        var box12 = Named("12 ")
            .Where(code => Box($"12 {code}") != 0m)
            .OrderBy(code => Array.IndexOf(codeOrder, code) is var i && i >= 0 ? i : codeOrder.Length)
            .ThenBy(code => code, StringComparer.Ordinal)
            .Select(code => (code, Box($"12 {code}")))
            .ToList();

        var states = Named("16 ").Union(Named("17 "))
            .Order(StringComparer.Ordinal)
            .Select(state => new UsW2State(state, StateAccount(setup, state), Box($"16 {state}"), Box($"17 {state}")))
            .ToList();

        var locals = Named("18 ").Union(Named("19 "))
            .Select(areaId => new UsW2Local(localName(areaId), Box($"18 {areaId}"), Box($"19 {areaId}"), areaId, AreaState(areaId)))
            .OrderBy(l => l.Name, StringComparer.Ordinal)
            .ThenBy(l => l.AreaId, StringComparer.Ordinal)
            .ToList();

        var box14 = Named(Box14Prefix)
            .Where(label => Box($"{Box14Prefix}{label}") != 0m)
            .Order(StringComparer.Ordinal)
            .Select(label => (label, Box($"{Box14Prefix}{label}")))
            .ToList();

        // A filing without the box 13 ticks reads today's, which is all there is to go on.
        var statutory = boxes.TryGetValue(StatutoryBox, out var wasStatutory) ? wasStatutory != 0m : employee.Us?.StatutoryEmployee == true;
        var retirement = boxes.TryGetValue(RetirementBox, out var wasRetirement) ? wasRetirement != 0m : CoveredByPlan(employee, box12);

        return new UsW2(employee, Box("1"), Box("2"), Box("3"), Box("4"), Box("5"), Box("6"), box12, statutory, retirement, states, locals)
        {
            Year = year,
            Box7 = Box("7"),
            TippedOccupationCode = Named(Box14bPrefix).Where(code => Box($"{Box14bPrefix}{code}") != 0m).Order(StringComparer.Ordinal).FirstOrDefault(),
            Box14 = box14,
        };
    }

    /// <summary>Whether <paramref name="key"/> is a box 13 tick the filing has no figure for, so there is nothing to compare.</summary>
    private static bool Unkept(Dictionary<string, decimal> filed, string key) =>
        BoxOf(key).StartsWith(Box13Prefix, StringComparison.Ordinal) && !filed.ContainsKey(key);

    // The General Instructions for Forms W-2 and W-3 tick box 13 for anyone active in a 401(k) or SIMPLE plan, which a box 12 D or S deferral shows.
    private static bool CoveredByPlan(Employee employee, IEnumerable<(string Code, decimal Amount)> box12) =>
        employee.Us?.RetirementPlan == true || box12.Any(c => c.Code is "D" or "S" && c.Amount > 0m);

    private static string OccupationCode(Employee employee) =>
        string.IsNullOrWhiteSpace(employee.Us?.TippedOccupationCode) ? UsTippedOccupations.NotListed : employee.Us.TippedOccupationCode.Trim();

    private static string LocalKey(UsW2Local local) => local.AreaId.Length > 0 ? local.AreaId : local.Name;

    // Maryland's Employer Withholding Guide asks for county tax in box 17 with the state's, and OAR 150-316-0359 asks for Oregon's statewide transit tax in box 14.
    private static W2Place LocalPlace(string areaId) => areaId == OregonTransitArea ? W2Place.Box14
        : AreaState(areaId) == "MD" ? W2Place.StateTax
        : W2Place.Local;

    private static bool CountsAsStateTax(string code) =>
        code.StartsWith(LocalPrefix, StringComparison.Ordinal) && LocalPlace(code[LocalPrefix.Length..]) == W2Place.StateTax;

    /// <summary>Whether a tax line is the state's income tax as box 17 and the state's returns count it: its own withholding, or a local tax added to it.</summary>
    private static bool IsStateTax(string code, string state) =>
        code == StatePrefix + state || (CountsAsStateTax(code) && AreaState(code[LocalPrefix.Length..]) == state);

    // Indiana's Information Bulletin #16 asks for "C" and the county code, New York's IT-2 for NYC or Yonkers, and Portland for METRO or MULT.
    private static string LocalityLabel(string areaId, string name) => areaId switch
    {
        "NY-NYC" => "NYC",
        "NY-YONKERS" => "Yonkers",
        "OR-METRO" => "METRO",
        "OR-MULT" => "MULT",
        _ when AreaState(areaId) == "IN" => "C" + areaId[3..],
        _ => name,
    };

    // A tax only the employer pays, such as TriMet's, withholds nothing from the employee, so it has no W-2 locality and no withheld line on its return.
    private static bool EmployerOnly(IEnumerable<UsTaxLine> lines) =>
        lines.All(t => t.Employee == 0m) && lines.Any(t => t.Employer != 0m);

    // Every area id starts with its state's code and a dash, such as MD-03 or OH-18000.
    private static string AreaState(string areaId) => areaId.IndexOf('-') == 2 ? areaId[..2] : string.Empty;

    // A county added to box 17 has the same wages as its state's box 16, so its wages count only when the state has no line of its own.
    private static decimal StateWages(IEnumerable<UsTaxLine> lines)
    {
        var own = lines.Where(t => t.Code.StartsWith(StatePrefix, StringComparison.Ordinal)).ToList();
        return own.Count > 0 ? own.Sum(t => t.TaxableWages) : lines.Sum(t => t.TaxableWages);
    }

    /// <summary>The box 14a label for a state tax withheld from pay, using the label a state names where its guidance gives one.</summary>
    private static string Box14Label(string code)
    {
        if (code == LocalPrefix + OregonTransitArea)
            return "ORSTT W/H";

        if (code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal))
        {
            var state = code[UnemploymentPrefix.Length..];

            // NJ-WT asks for unemployment, the Supplemental Workforce Fund and the Workforce Development Partnership Fund as one amount.
            return state == "NJ" ? "NJ UI/WF/SWF" : $"{state} SUI";
        }

        var parts = code[ProgramPrefix.Length..].Split(':', 2);
        var (programState, program) = (parts[0], parts.Length > 1 ? parts[1] : string.Empty);
        return (programState, program.ToUpperInvariant()) switch
        {
            ("CA", "SDI") => "CASDI",
            ("CO", "FAMLI") => "FAMLI",
            ("MA", "PFML") => "MAPFML",
            ("ME", "PFML") => "MEPFML",
            ("NJ", "TDI") => "NJ DI",
            ("NY", "DBL") => "NY SDI",
            _ => $"{programState} {program.ToUpperInvariant().Replace('-', ' ')}",
        };
    }

    /// <summary>A W-2 of zeros, for an employee whose pay for the year has all been taken off since filing.</summary>
    private static UsW2 EmptyW2(Employee employee, int year) =>
        new(employee, 0m, 0m, 0m, 0m, 0m, 0m, [], employee.Us?.StatutoryEmployee == true, CoveredByPlan(employee, []), [], [])
        {
            Year = year,
        };

    #endregion

    #region Federal returns

    /// <summary>The Form 941 worksheet for one quarter. A line with two columns has its wages under "5a wages" and its tax under "5a".</summary>
    public static IReadOnlyList<UsFormLine> Form941(CompanyData data, int year, int quarter, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return Form941Worksheet(data, year, quarter, rates).Lines;
    }

    /// <summary>The uncollected tip tax a return could not take off because it is more than the return's tax, which needs a correction of the earlier return: Form 941 for a quarter, Form 944 when <paramref name="quarter"/> is null.</summary>
    public static decimal TipAdjustmentHeldBack(CompanyData data, int year, int? quarter, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return quarter is { } q ? Form941Worksheet(data, year, q, rates).HeldBack : Form944Worksheet(data, year, rates).HeldBack;
    }

    private static (List<UsFormLine> Lines, decimal HeldBack) Form941Worksheet(CompanyData data, int year, int quarter, UsPayrollRateService? rates)
    {
        var quarterEnd = new DateTime(year, quarter * 3, 1).AddMonths(1).AddDays(-1);
        var federal = FederalFor(rates, year, quarterEnd);
        var all = Pieces(data, year, rates);
        var pieces = all.Where(p => p.Quarter == quarter).ToList();

        var socialSecurityWages = pieces.Sum(p => p.Wages(SocialSecurity));
        var socialSecurityTips = pieces.Sum(p => p.TipWages(SocialSecurity));
        var medicareWages = pieces.Sum(p => p.Wages(Medicare));
        var additionalWages = AdditionalMedicareWages(all, quarter, federal.Medicare.AdditionalThreshold);

        var line3 = pieces.Sum(p => p.Withheld(Federal));
        var (line5a, line5b) = SocialSecurityTax(socialSecurityWages, socialSecurityTips, federal);
        var line5c = Round(medicareWages * BothShares(federal.Medicare.Rate));
        var line5d = Round(additionalWages * federal.Medicare.AdditionalRate);
        var line6 = line3 + line5a + line5b + line5c + line5d;
        var line7 = FractionsOfCents(pieces, socialSecurityWages, medicareWages, line5d, federal);
        var lapsed = LapsedTipTax(data, year, quarter);
        var (line9, heldBack) = TipAdjustment(line6 + line7, TipTaxDropped(pieces, lapsed));
        var line10 = line6 + line7 + line9;

        List<UsFormLine> lines =
        [
            Form941Line("1", EmployeesPaidFor(data, new DateTime(year, quarter * 3, 12))),
            Form941Line("2", pieces.Sum(p => p.IncomeWages)),
            Form941Line("3", line3),
            Form941Line("5a wages", socialSecurityWages - socialSecurityTips),
            Form941Line("5a", line5a),
        ];

        if (socialSecurityTips != 0m)
        {
            lines.Add(Form941Line("5b wages", socialSecurityTips));
            lines.Add(Form941Line("5b", line5b));
        }

        lines.AddRange(
        [
            Form941Line("5c wages", medicareWages),
            Form941Line("5c", line5c),
            Form941Line("5d wages", additionalWages),
            Form941Line("5d", line5d),
            Form941Line("6", line6),
            Form941Line("7", line7),
        ]);

        if (line9 != 0m)
            lines.Add(Form941Line("9", line9));

        lines.AddRange(
        [
            Form941Line("10", line10),
            Form941Line("12", line10),
            Form941Line("13", Deposits(data, IrsAgencyId, year, quarter)),
        ]);

        // The Form 941 instructions have a semiweekly depositor for any part of the quarter file Schedule B, and a monthly one owing $2,500 or more fill in line 16.
        if (SemiweeklyBy(data, year, quarterEnd, rates))
        {
            lines.AddRange(Form941ScheduleB(data, year, quarter, rates));
        }
        else if (line10 >= DeMinimis(rates, year, quarterEnd))
        {
            var months = LiabilityBy(pieces, federal, p => (p.Date.Month - 1) % 3, 3, LapsedBy(lapsed, day => (day.Month - 1) % 3, 3));
            for (var month = 0; month < 3; month++)
                lines.Add(Form941Line($"16 month {month + 1}", months[month]));
            lines.Add(Form941Line("16 total", months.Sum()));
        }

        return (lines, heldBack);
    }

    /// <summary>Schedule B (Form 941): the tax liability of each day wages were paid, keyed "B 2026-08-14", each month's total, and the quarter's, which equals line 12.</summary>
    public static IReadOnlyList<UsFormLine> Form941ScheduleB(CompanyData data, int year, int quarter, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var federal = FederalFor(rates, year, new DateTime(year, quarter * 3, 1).AddMonths(1).AddDays(-1));
        var pieces = Pieces(data, year, rates).Where(p => p.Quarter == quarter).ToList();

        var lines = new List<UsFormLine>();
        var months = new decimal[3];
        var days = pieces.Select(p => p.Date.Date).Distinct().Order().ToList();
        var byDay = LiabilityBy(pieces, federal, p => days.IndexOf(p.Date.Date), days.Count,
            LapsedBy(LapsedTipTax(data, year, quarter), day => FirstPayOnOrAfter(days, day), days.Count));

        for (var i = 0; i < days.Count; i++)
        {
            months[(days[i].Month - 1) % 3] += byDay[i];
            lines.Add(new UsFormLine($"{ScheduleBPrefix}{days[i].ToString(ScheduleBDate, CultureInfo.InvariantCulture)}", "Tax liability for the day", byDay[i]));
        }

        for (var month = 1; month <= 3; month++)
            lines.Add(new UsFormLine($"{ScheduleBPrefix}month {month}", "Tax liability for the month", months[month - 1]));

        lines.Add(new UsFormLine($"{ScheduleBPrefix}total", "Total liability for the quarter", byDay.Sum()));
        return lines;
    }

    /// <summary>Whether the fractions-of-cents line (941 line 7, 944 line 6) is more than rounding each pay to the cent explains, which points to a mistyped amount.</summary>
    public static bool FractionsOfCentsLookOff(CompanyData data, int year, int? quarter, decimal adjustment, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        // Each pay rounds Social Security and Medicare to the cent, and an Earlier this year total can hold a pay a week since January.
        var pieces = Pieces(data, year, rates).Where(p => quarter == null || p.Quarter == quarter).ToList();
        var pays = pieces.Sum(p => p.Run != null ? 1 : p.Date.DayOfYear / 7 + 1);

        // Form 944 has no line 9, so its line 6 also holds the tip tax given up, which is not rounding.
        var fractions = quarter == null ? adjustment - Form944Worksheet(data, year, rates).TipPart : adjustment;
        return Math.Abs(fractions) > 0.01m * pays + 0.02m;
    }

    /// <summary>Form 945-A for a semiweekly Form 944 filer: the tax liability of each day wages were paid, keyed "945-A 2026-08-14", each month's total, and the year's, which equals line 9.</summary>
    private static IEnumerable<UsFormLine> Form945A(List<Piece> pieces, UsFederalRates federal, List<(DateTime Day, decimal Amount)> lapsed)
    {
        var months = new decimal[12];
        var days = pieces.Select(p => p.Date.Date).Distinct().Order().ToList();
        var byDay = LiabilityBy(pieces, federal, p => days.IndexOf(p.Date.Date), days.Count, LapsedBy(lapsed, day => FirstPayOnOrAfter(days, day), days.Count));

        for (var i = 0; i < days.Count; i++)
        {
            months[days[i].Month - 1] += byDay[i];
            yield return new UsFormLine($"{Form945APrefix}{days[i].ToString(ScheduleBDate, CultureInfo.InvariantCulture)}", "Tax liability for the day", byDay[i]);
        }

        for (var month = 1; month <= 12; month++)
            yield return new UsFormLine($"{Form945APrefix}month {month}", "Tax liability for the month", months[month - 1]);

        yield return new UsFormLine($"{Form945APrefix}total", "Total liability for the year", byDay.Sum());
    }

    /// <summary>Whether a Form 941 or state withholding line is a head count rather than an amount of money.</summary>
    public static bool IsCount(UsFormLine line) => line.Line is "1" or TippedEmployeesLine;

    /// <summary>The Form 944 worksheet for the year, for an employer who files once a year instead of quarterly. A line with two columns has its wages under "4a wages" and its tax under "4a".</summary>
    public static IReadOnlyList<UsFormLine> Form944(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return Form944Worksheet(data, year, rates).Lines;
    }

    private static (List<UsFormLine> Lines, decimal TipPart, decimal HeldBack) Form944Worksheet(CompanyData data, int year, UsPayrollRateService? rates)
    {
        var federal = FederalFor(rates, year, new DateTime(year, 12, 31));
        var pieces = Pieces(data, year, rates);

        var socialSecurityWages = pieces.Sum(p => p.Wages(SocialSecurity));
        var socialSecurityTips = pieces.Sum(p => p.TipWages(SocialSecurity));
        var medicareWages = pieces.Sum(p => p.Wages(Medicare));
        var additionalWages = pieces.GroupBy(p => p.EmployeeId)
            .Sum(g => Math.Max(0m, g.Sum(p => p.Wages(Medicare)) - federal.Medicare.AdditionalThreshold));

        var line2 = pieces.Sum(p => p.Withheld(Federal));
        var (line4a, line4b) = SocialSecurityTax(socialSecurityWages, socialSecurityTips, federal);
        var line4c = Round(medicareWages * BothShares(federal.Medicare.Rate));
        var line4d = Round(additionalWages * federal.Medicare.AdditionalRate);
        var line4e = line4a + line4b + line4c + line4d;
        var line5 = line2 + line4e;
        var fractions = FractionsOfCents(pieces, socialSecurityWages, medicareWages, line4d, federal);
        var lapsed = LapsedTipTax(data, year, null);
        var (tipPart, heldBack) = TipAdjustment(line5 + fractions, TipTaxDropped(pieces, lapsed));
        var line6 = fractions + tipPart;
        var line7 = line5 + line6;
        var yearEnd = new DateTime(year, 12, 31);

        List<UsFormLine> lines =
        [
            Form944Line("1", pieces.Sum(p => p.IncomeWages)),
            Form944Line("2", line2),
            Form944Line("4a wages", socialSecurityWages - socialSecurityTips),
            Form944Line("4a", line4a),
        ];

        if (socialSecurityTips != 0m)
        {
            lines.Add(Form944Line("4b wages", socialSecurityTips));
            lines.Add(Form944Line("4b", line4b));
        }

        lines.AddRange(
        [
            Form944Line("4c wages", medicareWages),
            Form944Line("4c", line4c),
            Form944Line("4d wages", additionalWages),
            Form944Line("4d", line4d),
            Form944Line("4e", line4e),
            Form944Line("5", line5),
            Form944Line("6", line6),
            Form944Line("7", line7),
            Form944Line("9", line7),
            Form944Line("10", Deposits(data, IrsAgencyId, year)),
        ]);

        // The Form 944 instructions have a semiweekly depositor complete Form 945-A, and a monthly one owing $2,500 or more give each month's liability on line 13.
        if (SemiweeklyBy(data, year, yearEnd, rates))
        {
            lines.AddRange(Form945A(pieces, federal, lapsed));
        }
        else if (line7 >= DeMinimis(rates, year, yearEnd))
        {
            var months = LiabilityBy(pieces, federal, p => p.Date.Month - 1, 12, LapsedBy(lapsed, day => day.Month - 1, 12));
            for (var month = 0; month < 12; month++)
                lines.Add(Form944Line($"13{(char)('a' + month)}", months[month]));
            lines.Add(Form944Line("13m", months.Sum()));
        }

        return (lines, tipPart, heldBack);
    }

    /// <summary>The Form 940 worksheet for the year.</summary>
    public static IReadOnlyList<UsFormLine> Form940(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var federal = FederalFor(rates, year, new DateTime(year, 12, 31));
        var futa = federal.Futa;
        var pieces = Pieces(data, year, rates);
        var line3 = pieces.Sum(p => p.Gross);
        var line4 = pieces.Sum(p => p.Gross - p.FutaSubject);
        var line5 = pieces.GroupBy(p => p.EmployeeId)
            .Sum(g => Math.Max(0m, g.Sum(p => p.FutaSubject) - futa.WageBase));
        var line6 = line4 + line5;
        var line7 = line3 - line6;
        var line8 = Round(line7 * (futa.GrossRate - futa.MaxCredit));
        var scheduleA = ScheduleA(pieces, federal);
        var line11 = scheduleA.Where(l => !l.Line.EndsWith(WagesSuffix, StringComparison.Ordinal)).Sum(l => l.Amount);
        var line12 = line8 + line11;

        List<UsFormLine> lines =
        [
            Form940Line("3", line3),
            Form940Line("4", line4),
            Form940Line("5", line5),
            Form940Line("6", line6),
            Form940Line("7", line7),
            Form940Line("8", line8),
            Form940Line("11", line11),
            Form940Line("12", line12),
        ];

        // The Form 940 instructions fill in Part 5 only when line 12 is more than $500, with the fourth quarter taking what the first three leave of line 12.
        if (line12 > futa.DepositThreshold)
        {
            var quarters = new decimal[4];
            foreach (var employee in pieces.GroupBy(p => p.EmployeeId))
            {
                var left = futa.WageBase;
                foreach (var piece in employee.Where(p => p.FutaSubject > 0m).OrderBy(p => p.Date))
                {
                    var taxable = Math.Min(piece.FutaSubject, left);
                    left -= taxable;
                    quarters[piece.Quarter - 1] += taxable;
                }
            }

            var first = quarters.Take(3).Select(wages => Round(wages * (futa.GrossRate - futa.MaxCredit))).ToList();
            lines.Add(Form940Line("16a", first[0]));
            lines.Add(Form940Line("16b", first[1]));
            lines.Add(Form940Line("16c", first[2]));
            lines.Add(Form940Line("16d", line12 - first.Sum()));
            lines.Add(Form940Line("17", line12));
        }

        lines.AddRange(scheduleA);
        return lines;
    }

    /// <summary>The IRS liability on <paramref name="pieces"/> before 941 line 9: income tax withheld, the employee's Social Security and Medicare as charged, and the employer's share as Form 941 line 5 figures it, so with line 9 it equals line 12.</summary>
    private static decimal IrsLiability(IReadOnlyCollection<Piece> pieces, UsFederalRates federal)
    {
        var socialSecurityWages = pieces.Sum(p => p.Wages(SocialSecurity));
        var (onWages, onTips) = SocialSecurityTax(socialSecurityWages, pieces.Sum(p => p.TipWages(SocialSecurity)), federal);
        var medicareWages = pieces.Sum(p => p.Wages(Medicare));

        return pieces.Sum(p => p.Withheld(Federal) + p.Charged(SocialSecurity) + p.Charged(Medicare))
               + onWages + onTips - Round(socialSecurityWages * federal.SocialSecurity.Rate)
               + Round(medicareWages * BothShares(federal.Medicare.Rate)) - Round(medicareWages * federal.Medicare.Rate);
    }

    /// <summary>Each period's IRS liability, as the liability through its end less the liability before it so the periods add up to the return's total to the cent, less the tip tax given up in it; <paramref name="lapsed"/> has one more slot, for what falls after every period.</summary>
    private static decimal[] LiabilityBy(List<Piece> pieces, UsFederalRates federal, Func<Piece, int> periodOf, int periods, decimal[] lapsed)
    {
        var liabilities = new decimal[periods];
        var before = 0m;
        var carried = 0m;
        for (var period = 0; period < periods; period++)
        {
            var through = IrsLiability(pieces.Where(p => periodOf(p) <= period).ToList(), federal);
            var dropped = pieces.Where(p => periodOf(p) == period).Sum(p => p.TipTaxDropped) + lapsed[period] + carried;
            var owed = through - before - dropped;
            before = through;

            // The Form 941 instructions have a period whose adjustment is more than its liability show zero and carry the rest to the next.
            carried = dropped != 0m && owed < 0m ? -owed : 0m;
            liabilities[period] = carried > 0m ? 0m : owed;
        }

        // What is still to come off at the end comes off the latest periods first without taking one below zero.
        var left = carried + lapsed[periods];
        for (var period = periods - 1; period >= 0 && left > 0m; period--)
        {
            var cut = Math.Clamp(liabilities[period], 0m, left);
            liabilities[period] -= cut;
            left -= cut;
        }

        return liabilities;
    }

    /// <summary>The lapsed shortfalls by the period <paramref name="periodOf"/> gives each one's day, with a last slot for any after every period.</summary>
    private static decimal[] LapsedBy(IEnumerable<(DateTime Day, decimal Amount)> lapsed, Func<DateTime, int> periodOf, int periods)
    {
        var by = new decimal[periods + 1];
        foreach (var (day, amount) in lapsed)
            by[Math.Clamp(periodOf(day), 0, periods)] += amount;
        return by;
    }

    /// <summary>The first of the ordered pay days on or after <paramref name="day"/>, or the count when there is none, since a liability can only be lowered on a day that has one.</summary>
    private static int FirstPayOnOrAfter(List<DateTime> days, DateTime day)
    {
        var index = days.FindIndex(d => d >= day.Date);
        return index < 0 ? days.Count : index;
    }

    /// <summary>Lines 5a and 5b of Form 941, or 4a and 4b of Form 944: Social Security on wages and on tips, each rounded on its own line.</summary>
    private static (decimal OnWages, decimal OnTips) SocialSecurityTax(decimal wages, decimal tips, UsFederalRates federal) =>
        (Round((wages - tips) * BothShares(federal.SocialSecurity.Rate)), Round(tips * BothShares(federal.SocialSecurity.Rate)));

    /// <summary>Each part of a pay run's Social Security and Medicare shortfall on tips that a later pay wrote off or that is still open, by employee.</summary>
    private static List<(string EmployeeId, UsTipPart Part)> TipLapses(CompanyData data, int year) =>
        data.PayRuns
            .Where(r => Counts(r) && r.PayDate.Year == year)
            .SelectMany(r => r.Lines.Where(l => l.Us != null).Select(l => (r.PayDate, Line: l)))
            .GroupBy(x => x.Line.EmployeeId, StringComparer.Ordinal)
            .SelectMany(g => UsTips.Parts(g.SelectMany(x => x.Line.Us!.Taxes.Where(t => t.Code is SocialSecurity or Medicare).Select(t => (x.PayDate, t))))
                .Where(p => p.Outcome != UsTipOutcome.Collected)
                .Select(p => (EmployeeId: g.Key, Part: p)))
            .ToList();

    /// <summary>Each pay run shortfall on tips that no pay collected, dated the last day a pay could collect it, since it is uncollected for good after that day whenever a pay records the write-off.</summary>
    private static List<(DateTime Day, decimal Amount)> LapsedTipTax(CompanyData data, int year, int? quarter) =>
        TipLapses(data, year)
            .Select(l => (Day: UsTips.CollectBy(l.Part.PaidOn), l.Part.Amount))
            .Where(s => quarter == null || QuarterOf(s.Day) == quarter)
            .ToList();

    /// <summary>The tip tax a return gives up: what its pays wrote off or dropped, and the shortfalls that lapsed in its period.</summary>
    private static decimal TipTaxDropped(IEnumerable<Piece> pieces, IEnumerable<(DateTime Day, decimal Amount)> lapsed) =>
        pieces.Sum(p => p.TipTaxDropped) + lapsed.Sum(l => l.Amount);

    /// <summary>The negative tip adjustment (941 line 9, part of 944 line 6), held back where it would take the return's tax below zero, which the instructions do not allow.</summary>
    private static (decimal Adjustment, decimal HeldBack) TipAdjustment(decimal taxBefore, decimal dropped)
    {
        var heldBack = Math.Clamp(dropped - taxBefore, 0m, Math.Max(0m, dropped));
        return (-(dropped - heldBack), heldBack);
    }

    /// <summary>Pub. 15 section 13's fractions-of-cents adjustment: the Social Security and Medicare charged to employees, collected or not, less the employee share of the return's line 5 (941) or line 4 (944).</summary>
    private static decimal FractionsOfCents(List<Piece> pieces, decimal socialSecurityWages, decimal medicareWages, decimal additionalMedicare,
        UsFederalRates federal) =>
        pieces.Sum(p => p.Charged(SocialSecurity) + p.Charged(Medicare))
        - (Round(socialSecurityWages * federal.SocialSecurity.Rate) + Round(medicareWages * federal.Medicare.Rate) + additionalMedicare);

    /// <summary>Whether the employer deposits semiweekly by the end of a return's period: by setup, or because the $100,000 next-day rule applied since the start of the year before.</summary>
    private static bool SemiweeklyBy(CompanyData data, int year, DateTime periodEnd, UsPayrollRateService? rates)
    {
        var setup = data.Settings.Company.UsPayroll;
        if (setup?.IrsDepositSchedule == UsIrsDepositSchedule.Semiweekly)
            return true;

        var service = rates ?? UsPayrollRateService.Shared;
        var liabilities = data.PayRuns
            .Where(r => Counts(r) && r.PayDate.Year >= year - 1 && r.PayDate.Date <= periodEnd)
            .SelectMany(r => r.Lines
                .Where(l => l.Us != null)
                .SelectMany(l => l.Us!.Taxes)
                .Where(t => t.AgencyId == IrsAgencyId && t.Code != Futa)
                .Select(t => new UsIrsLiability(r.PayDate, t.Employee + t.Employer)));

        return UsDueDates.Irs(liabilities, UsIrsDepositSchedule.Monthly, setup?.FilesForm944 == true,
                day => EditionFor(service, day.Year, day)?.Federal.Deposits ?? new UsDepositRules(), [], periodEnd)
            .Values.Any(d => d.NextDay);
    }

    private static decimal DeMinimis(UsPayrollRateService? rates, int year, DateTime periodEnd) =>
        EditionFor(rates, year, periodEnd)?.Federal.Deposits.QuarterlyDeMinimis ?? 0m;

    /// <summary>Schedule A (Form 940) when wages were paid in more than one state or a credit reduction state: each state's credit reduction keyed "A OH", and a reduction state's FUTA wages keyed "A CA wages".</summary>
    private static List<UsFormLine> ScheduleA(List<Piece> pieces, UsFederalRates federal)
    {
        var futa = federal.Futa;
        var wages = new SortedDictionary<string, Dictionary<string, decimal>>(StringComparer.Ordinal);

        // Each employee's $7,000 is used up in date order, so the state paid first holds the wages, as in the schedule's Example 2.
        foreach (var employee in pieces.GroupBy(p => p.EmployeeId))
        {
            var left = futa.WageBase;
            foreach (var piece in employee.Where(p => p.FutaSubject > 0m && p.State.Length > 0).OrderBy(p => p.Date))
            {
                var taxable = Math.Min(piece.FutaSubject, left);
                left -= taxable;

                var state = piece.State.ToUpperInvariant();
                if (!wages.TryGetValue(state, out var byEmployee))
                    wages[state] = byEmployee = new Dictionary<string, decimal>(StringComparer.Ordinal);
                byEmployee[employee.Key] = byEmployee.GetValueOrDefault(employee.Key) + taxable;
            }
        }

        bool Reduces(string state) => futa.CreditReductions.Any(r => string.Equals(r.Key, state, StringComparison.OrdinalIgnoreCase) && r.Value > 0m);

        var lines = new List<UsFormLine>();
        if (wages.Count < 2 && !wages.Keys.Any(Reduces))
            return lines;

        foreach (var (state, byEmployee) in wages)
        {
            if (Reduces(state))
            {
                lines.Add(new UsFormLine($"{ScheduleAPrefix}{state}{WagesSuffix}", "FUTA taxable wages", byEmployee.Values.Sum()));
                lines.Add(new UsFormLine($"{ScheduleAPrefix}{state}", "Credit reduction", UsFicaFuta.FutaCreditReduction(federal, byEmployee.Values, state)));
            }
            else
            {
                lines.Add(new UsFormLine($"{ScheduleAPrefix}{state}", "Credit reduction", 0m));
            }
        }

        return lines;
    }

    #endregion

    #region State and local returns

    /// <summary>The states with withholding or unemployment figures in <paramref name="year"/>, by code.</summary>
    public static IReadOnlyList<string> States(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return Pieces(data, year, rates)
            .SelectMany(p => p.Taxes)
            .Select(t => t.Code.StartsWith(StatePrefix, StringComparison.Ordinal) ? t.Code[StatePrefix.Length..]
                : t.Code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal) ? t.Code[UnemploymentPrefix.Length..]
                : CountsAsStateTax(t.Code) ? AreaState(t.Code[LocalPrefix.Length..])
                : null)
            .OfType<string>()
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>One state's withholding return and unemployment wage report for a quarter, or only the one <paramref name="form"/> names: the totals, then each employee's lines keyed "{employee id}|{line}" by name.</summary>
    public static IReadOnlyList<UsFormLine> StateQuarter(CompanyData data, string state, int year, int quarter,
        UsFormKind? form = null, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var all = Pieces(data, year, rates);
        var pieces = all.Where(p => p.Quarter == quarter).ToList();
        var withholding = StatePrefix + state;
        var unemployment = UnemploymentPrefix + state;
        var lines = new List<UsFormLine>();

        // The year's latest edition decides, as it does for whether the window shows a withholding return at all.
        var yearEnd = new DateTime(year, 12, 31);
        var hasIncomeTax = EditionFor(rates, year, yearEnd)?.StateFor(state, yearEnd)?.HasIncomeTax == true;

        void Programs(params string[] agencies)
        {
            var programs = all.SelectMany(p => p.Taxes)
                .Where(t => t.Code.StartsWith($"{ProgramPrefix}{state}:", StringComparison.Ordinal) && agencies.Contains(t.AgencyId))
                .GroupBy(t => t.Code)
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            foreach (var program in programs)
            {
                var name = program.Select(t => t.Name).FirstOrDefault(n => n.Length > 0) ?? Box14Label(program.Key);
                lines.Add(new UsFormLine($"{program.Key}{WagesSuffix}", name, pieces.Sum(p => p.Wages(program.Key))));
                if (program.Any(t => t.Employee != 0m))
                    lines.Add(new UsFormLine($"{program.Key} employee", name, pieces.Sum(p => p.Withheld(program.Key))));
                if (program.Any(t => t.Employer != 0m))
                    lines.Add(new UsFormLine($"{program.Key} employer", name, pieces.Sum(p => p.EmployerTax(program.Key))));
            }
        }

        void Section(List<Piece> paid, IEnumerable<UsFormLine> totals, params (string Line, Func<Piece, decimal> Amount)[] figures)
        {
            foreach (var (line, amount) in figures)
                lines.Add(StateLine(line, paid.Sum(amount)));
            lines.AddRange(totals);

            foreach (var employee in paid.GroupBy(p => p.EmployeeId).OrderBy(g => g.First().EmployeeName, StringComparer.CurrentCultureIgnoreCase))
            {
                foreach (var (line, amount) in figures)
                    lines.Add(new UsFormLine($"{employee.Key}{W2BoxSeparator}{line}", StateLabel(line), employee.Sum(amount)));
            }
        }

        if (form is null or UsFormKind.StateWithholding)
        {
            var paid = pieces.Where(p => p.Taxes.Any(t => IsStateTax(t.Code, state))).ToList();
            var quarterEnd = new DateTime(year, quarter * 3, 1).AddMonths(1).AddDays(-1);
            var wantsTips = EditionFor(rates, year, quarterEnd)?.StateFor(state, quarterEnd)?.QuarterlyTipTotals == true;

            Section(paid, wantsTips ? TipTotals(paid) : [],
                ("withholding gross", p => p.Gross),
                ("withholding wages", p => p.StateWagesFor(state)),
                ("withholding tax", p => p.StateWithheld(state)));

            // A program paid to the withholding agency goes on its return, such as Vermont's child care contribution on the WHT-436.
            if (hasIncomeTax)
                Programs(withholding);
        }

        if (form is null or UsFormKind.StateUnemployment)
        {
            List<UsFormLine> taxes = [StateLine("unemployment tax", pieces.Sum(p => p.EmployerTax(unemployment)))];
            if (all.Any(p => p.Withheld(unemployment) != 0m))
                taxes.Add(StateLine("unemployment employee tax", pieces.Sum(p => p.Withheld(unemployment))));

            Section(pieces.Where(p => p.Taxes.Any(t => t.Code == unemployment)).ToList(), taxes,
                ("unemployment gross", p => p.UnemploymentSubject),
                ("unemployment wages", p => p.Wages(unemployment)));

            // A program paid to the unemployment agency goes on its report, such as California's ETT on the DE 9, and so does one paid to the state where there is no withholding return.
            if (hasIncomeTax)
                Programs(unemployment);
            else
                Programs(unemployment, withholding);
        }

        return lines;
    }

    /// <summary>Every tip recorded in the quarter, taxed or not, and how many employees had any, for a return that asks for them.</summary>
    private static IEnumerable<UsFormLine> TipTotals(List<Piece> paid)
    {
        var tipped = paid.GroupBy(p => p.EmployeeId).Select(g => g.Sum(p => p.TaxedTips + p.UntaxedTips)).Where(tips => tips > 0m).ToList();
        if (tipped.Count == 0)
            return [];

        return [StateLine("withholding tips", tipped.Sum()), StateLine(TippedEmployeesLine, tipped.Count)];
    }

    /// <summary>One state's withholding reconciliation for the year: what was withheld, and the part of the payments to the state that was that tax.</summary>
    public static IReadOnlyList<UsFormLine> StateYear(CompanyData data, string state, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var pieces = Pieces(data, year, rates);

        // Local tax that counts as the state's, such as Maryland county tax, is paid to its own collector.
        var collectors = pieces.SelectMany(p => p.Taxes)
            .Where(t => CountsAsStateTax(t.Code) && IsStateTax(t.Code, state))
            .Select(t => t.AgencyId)
            .Where(id => id.StartsWith(LocalPrefix, StringComparison.Ordinal) && id.Length > LocalPrefix.Length)
            .Distinct(StringComparer.Ordinal);

        return
        [
            StateLine("withholding wages", pieces.Sum(p => p.StateWagesFor(state))),
            StateLine("withholding tax", pieces.Sum(p => p.StateWithheld(state))),
            StateLine("withholding paid",
                Deposits(data, StatePrefix + state, year, code: StatePrefix + state) + collectors.Sum(agency => Deposits(data, agency, year))),
        ];
    }

    /// <summary>The local tax collectors with a return of their own in <paramref name="year"/>, by name; local tax counted as the state's goes on the state's return.</summary>
    public static IReadOnlyList<(string Id, string Name)> Collectors(CompanyData data, int year, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        return Pieces(data, year, rates)
            .SelectMany(p => p.Taxes)
            .Where(t => t.AgencyId.StartsWith(LocalPrefix, StringComparison.Ordinal) && t.AgencyId.Length > LocalPrefix.Length)
            .Where(t => !CountsAsStateTax(t.Code))
            .GroupBy(t => t.AgencyId[LocalPrefix.Length..])
            .Select(g => (Id: g.Key, Name: g.Select(t => t.AgencyName).FirstOrDefault(n => n.Length > 0) ?? g.Key))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>A wages line and a tax line, labelled with the area's name, for each area the collector has this year.</summary>
    public static IReadOnlyList<UsFormLine> LocalQuarter(CompanyData data, string collectorId, int year, int quarter,
        UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);

        var agency = LocalPrefix + collectorId;
        var areaSource = Areas(rates, year);
        var all = Pieces(data, year, rates);
        var pieces = all.Where(p => p.Quarter == quarter).ToList();
        var lines = new List<UsFormLine>();

        var areas = all.SelectMany(p => p.Taxes)
            .Where(t => t.AgencyId == agency)
            .GroupBy(t => t.Code)
            .Select(g => (Code: g.Key, Name: AreaName(g.Key, g, areaSource), EmployerOnly: EmployerOnly(g), Employer: g.Any(t => t.Employer != 0m)))
            .OrderBy(a => a.Name, StringComparer.Ordinal);

        foreach (var (code, name, employerOnly, employer) in areas)
        {
            var id = code[LocalPrefix.Length..];
            lines.Add(new UsFormLine($"{id} wages", name, pieces.Sum(p => p.Wages(code))));
            if (!employerOnly)
                lines.Add(new UsFormLine($"{id} tax", name, pieces.Sum(p => p.Withheld(code))));
            if (employer)
                lines.Add(new UsFormLine($"{id} employer", name, pieces.Sum(p => p.EmployerTax(code))));
        }

        return lines;
    }

    #endregion

    #region Filing

    /// <summary>The form as it was last marked filed, or null.</summary>
    public static UsFiledForm? FindFiled(CompanyData data, UsFormKind form, int year, int? quarter, string? jurisdiction)
    {
        ArgumentNullException.ThrowIfNull(data);

        return data.UsFiledForms?.LastOrDefault(f => Matches(f, form, year, quarter, jurisdiction));
    }

    /// <summary>Keeps <paramref name="lines"/> as the figures filed, in place of any earlier filing of the same form; a W-2 filing keeps each employee's SSN and name as they stand.</summary>
    public static UsFiledForm MarkFiled(CompanyData data, UsFormKind form, int year, int? quarter, string? jurisdiction,
        IReadOnlyList<UsFormLine> lines) =>
        MarkFiled(data, form, year, quarter, jurisdiction, lines, null);

    /// <summary>Keeps <paramref name="lines"/> as filed; a W-2 filing takes the SSN and name of the employees in <paramref name="refiled"/>, or of every employee when it is null, and keeps the rest as the earlier filing reported them.</summary>
    private static UsFiledForm MarkFiled(CompanyData data, UsFormKind form, int year, int? quarter, string? jurisdiction,
        IReadOnlyList<UsFormLine> lines, IReadOnlySet<string>? refiled)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(lines);

        var before = form == UsFormKind.W2 ? FindFiled(data, form, year, quarter, jurisdiction) : null;
        var forms = data.UsFiledForms ??= [];
        forms.RemoveAll(f => Matches(f, form, year, quarter, jurisdiction));

        var figures = new Dictionary<string, decimal>();
        foreach (var line in lines)
            figures[line.Line] = line.Amount;

        var parts = new[]
        {
            form.ToString(),
            year.ToString(CultureInfo.InvariantCulture),
            quarter is { } q ? $"Q{q}" : null,
            jurisdiction,
        };

        var filed = new UsFiledForm
        {
            Id = string.Join("-", parts.Where(p => !string.IsNullOrEmpty(p))),
            Form = form,
            Year = year,
            Quarter = quarter,
            Jurisdiction = jurisdiction,
            FiledAt = DateTime.UtcNow,
            Figures = figures,
            W2Employees = form == UsFormKind.W2 ? FiledEmployees(data, figures.Keys, before, refiled) : null,
        };
        forms.Add(filed);
        return filed;
    }

    /// <summary>Each filed W-2's employee as reported: as they stand when the filing sends their W-2, and as the earlier filing kept them otherwise.</summary>
    private static Dictionary<string, UsFiledEmployee>? FiledEmployees(CompanyData data, IEnumerable<string> keys, UsFiledForm? before,
        IReadOnlySet<string>? refiled)
    {
        var employees = new Dictionary<string, UsFiledEmployee>(StringComparer.Ordinal);
        foreach (var id in keys.Select(EmployeeOf).Distinct(StringComparer.Ordinal))
        {
            if (refiled != null && !refiled.Contains(id))
            {
                if (before?.W2Employees?.GetValueOrDefault(id) is { } kept)
                    employees[id] = kept;
            }
            else if (data.Employees.FirstOrDefault(e => e.Id == id) is { } employee)
            {
                employees[id] = new UsFiledEmployee { Ssn = employee.Us?.Ssn?.Trim() ?? string.Empty, Name = employee.Name };
            }
        }

        return employees.Count > 0 ? employees : null;
    }

    /// <summary>The lines whose figure now differs from what was filed, each with the filed amount and the current one.</summary>
    public static IReadOnlyList<(UsFormLine Filed, decimal Now)> ChangedSinceFiled(CompanyData data, UsFiledForm filed,
        IReadOnlyList<UsFormLine> now, UsPayrollRateService? rates = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(filed);
        ArgumentNullException.ThrowIfNull(now);

        var changes = new List<(UsFormLine Filed, decimal Now)>();
        var current = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in now)
        {
            current.Add(line.Line);
            if (filed.Form == UsFormKind.W2 && Unkept(filed.Figures, line.Line))
                continue;

            var was = filed.Figures.GetValueOrDefault(line.Line);
            if (was != line.Amount)
                changes.Add((line with { Amount = was }, line.Amount));
        }

        // A line can drop off entirely, such as an employee whose only run was voided, and then it stands at zero.
        foreach (var (key, was) in filed.Figures)
        {
            if (!current.Contains(key) && was != 0m)
                changes.Add((new UsFormLine(key, GoneLabel(data, filed.Form, key, Areas(rates, filed.Year)), was), 0m));
        }

        return changes;
    }

    #endregion

    private static List<Piece> Pieces(CompanyData data, int year, UsPayrollRateService? rates)
    {
        var service = rates ?? UsPayrollRateService.Shared;
        var areas = Areas(service, year);
        var pieces = new List<Piece>();

        foreach (var run in data.PayRuns.Where(r => Counts(r) && r.PayDate.Year == year))
        {
            var edition = service.GetEdition(run.RateEditionId) ?? EditionFor(service, year, run.PayDate);
            var rules = edition?.Deductions;
            foreach (var line in run.Lines.Where(l => l.Us != null))
            {
                var us = line.Us!;
                var state = UnemploymentState(us.Taxes.Select(t => t.Code), line.Province);
                var taxedTips = us.TaxedCardTips + us.TaxedCashTips;

                // Tips in a month under $20 are not wages, and a pay that brings its month to $20 counts the month's earlier ones, so this can be below zero.
                var untaxedTips = us.CardTips + us.CashTips - taxedTips;
                var gross = line.GrossPay - untaxedTips;
                pieces.Add(new Piece(line.EmployeeId, line.EmployeeName, run.PayDate, gross, us.Taxes,
                    us.Deductions, us.EmployerHsa, us.OvertimePay, run, FutaSubjectWages(gross, us, rules), state,
                    UnemploymentSubjectWages(gross, us, rules, edition?.StateFor(state, run.PayDate)), taxedTips, untaxedTips));
            }
        }

        foreach (var employee in data.Employees)
        {
            if (employee.EarlierThisYear is not { } earlier || earlier.Year != year)
                continue;

            var whole = EarlierPiece(employee, earlier, earlier.PaidThrough, service, areas, year);
            if (earlier.UsQuarter is { } quarter && UsDueDates.Quarter(earlier.PaidThrough) > 1)
            {
                // The quarter's part is the year's less what came before it, so the two add up to the year's figures and wage bases stop where they did.
                var quarterStart = new DateTime(earlier.PaidThrough.Year, (UsDueDates.Quarter(earlier.PaidThrough) - 1) * 3 + 1, 1);
                var before = EarlierPiece(employee, BeforeQuarter(earlier, quarter), quarterStart.AddDays(-1), service, areas, year);
                pieces.Add(before);
                pieces.Add(Less(whole, before));
            }
            else
            {
                pieces.Add(whole);
            }
        }

        return pieces;
    }

    /// <summary>The form piece for pay from before Argo Books, dated <paramref name="date"/>.</summary>
    private static Piece EarlierPiece(Employee employee, EarlierThisYear earlier, DateTime date, UsPayrollRateService service,
        IUsLocalAreaSource areas, int year)
    {
        var earlierEdition = EditionFor(service, year, earlier.PaidThrough);
        var amounts = new List<UsTaxAmount>();
        foreach (var amount in earlier.UsTaxes.Where(t => t.Code != Futa))
        {
            if (amount.TaxableWages != 0m)
            {
                amounts.Add(new UsTaxAmount
                {
                    Code = amount.Code,
                    TaxableWages = UsYearToDate.EarlierWages(earlier, amount, employee.Us, earlierEdition),
                    Withheld = amount.Withheld,
                    Employer = amount.Employer,
                });
                continue;
            }

            // A row left at zero was not filled in, so it says nothing about that tax, but the state's wage report needs unemployment wages either way.
            var taxTyped = amount.Withheld != 0m || amount.Employer != 0m || EarlierTips(earlier, amount.Code, employee.Us) != (0m, 0m);
            var wages = taxTyped || amount.Code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal)
                ? EarlierFormWages(earlier, amount, employee.Us, earlierEdition)
                : 0m;
            if (wages != 0m || taxTyped)
                amounts.Add(new UsTaxAmount { Code = amount.Code, TaxableWages = wages, Withheld = amount.Withheld, Employer = amount.Employer });
        }

        // FUTA wages come from what exempts pay, as on a pay run, since a typed figure may be blank or already capped at $7,000.
        var futaWages = employee.Us?.ExemptFromFuta == true ? 0m : UsYearToDate.EarlierSubjectWages(earlier, UsTaxKind.Futa, earlierEdition);
        var futaPaid = earlier.UsTaxes.Where(t => t.Code == Futa).Sum(t => t.Withheld);
        if (futaWages != 0m || futaPaid != 0m)
            amounts.Add(new UsTaxAmount { Code = Futa, TaxableWages = futaWages, Withheld = futaPaid });

        var deductions = earlier.UsDeductions
            .Where(d => d.Amount != 0m)
            .Select(d => new UsDeductionLine { Kind = d.Kind, Amount = d.Amount })
            .ToList();
        var unemploymentState = UnemploymentState(earlier.UsTaxes.Select(t => t.Code), employee.Province);

        // A piece holds time-and-a-half pay, of which box 12 TT takes a third, so the typed premium is tripled.
        return new Piece(employee.Id, employee.Name, date, earlier.GrossPay,
            amounts.Select(a => EarlierTax(earlier, a, employee.Us, areas, earlierEdition)).ToList(), deductions,
            earlier.EmployerHsa, earlier.QualifiedOvertime * 3m, null, futaWages, unemploymentState,
            UsYearToDate.EarlierSubjectWages(earlier, UsTaxKind.Unemployment, earlierEdition, unemploymentState), earlier.UsTipsReported);
    }

    /// <summary>The earlier figures paid before PaidThrough's quarter: the year's less the quarter's, with deductions, HSA and overtime split by the share of gross pay, since only pay and taxes are asked for the quarter.</summary>
    private static EarlierThisYear BeforeQuarter(EarlierThisYear earlier, UsEarlierQuarter quarter)
    {
        var share = earlier.GrossPay == 0m ? 0m : Math.Clamp((earlier.GrossPay - quarter.GrossPay) / earlier.GrossPay, 0m, 1m);
        var before = earlier.Clone();
        before.UsQuarter = null;
        before.GrossPay = Math.Max(0m, earlier.GrossPay - quarter.GrossPay);
        foreach (var tax in before.UsTaxes)
        {
            if (quarter.UsTaxes.FirstOrDefault(q => q.Code == tax.Code) is not { } inQuarter)
                continue;

            // A blank year's wages are worked out from pay, so the part before the quarter is worked out the same way rather than going below zero.
            tax.TaxableWages = tax.TaxableWages == 0m ? 0m : Math.Max(0m, tax.TaxableWages - inQuarter.TaxableWages);
            tax.Withheld = Math.Max(0m, tax.Withheld - inQuarter.Withheld);
            tax.Employer = Math.Max(0m, tax.Employer - inQuarter.Employer);
        }

        foreach (var deduction in before.UsDeductions)
            deduction.Amount = Math.Round(deduction.Amount * share, 2, MidpointRounding.AwayFromZero);
        before.EmployerHsa = Math.Round(earlier.EmployerHsa * share, 2, MidpointRounding.AwayFromZero);
        before.QualifiedOvertime = Math.Round(earlier.QualifiedOvertime * share, 2, MidpointRounding.AwayFromZero);
        before.UsTipsReported = Math.Max(0m, earlier.UsTipsReported - quarter.UsTipsReported);
        before.UsSocialSecurityTips = Math.Max(0m, earlier.UsSocialSecurityTips - quarter.UsSocialSecurityTips);
        before.UsUncollectedSocialSecurity = Math.Max(0m, earlier.UsUncollectedSocialSecurity - quarter.UsUncollectedSocialSecurity);
        before.UsUncollectedMedicare = Math.Max(0m, earlier.UsUncollectedMedicare - quarter.UsUncollectedMedicare);
        return before;
    }

    /// <summary>What is left of <paramref name="whole"/> once <paramref name="part"/> is taken out, keeping the whole's date.</summary>
    private static Piece Less(Piece whole, Piece part)
    {
        var taxes = whole.Taxes.Select(t => part.Taxes.FirstOrDefault(p => p.Code == t.Code) is not { } p ? t : new UsTaxLine
        {
            Code = t.Code,
            Name = t.Name,
            AgencyId = t.AgencyId,
            AgencyName = t.AgencyName,
            Employee = t.Employee - p.Employee,
            Employer = t.Employer - p.Employer,
            TaxableWages = t.TaxableWages - p.TaxableWages,
            TipWages = t.TipWages - p.TipWages,
            TipShortfall = t.TipShortfall - p.TipShortfall,
            CollectedForEarlier = t.CollectedForEarlier - p.CollectedForEarlier,
            WrittenOff = t.WrittenOff - p.WrittenOff,
            Uncollected = t.Uncollected - p.Uncollected,
        }).ToList();
        var deductions = whole.Deductions.GroupBy(d => d.Kind).Select(g => new UsDeductionLine
        {
            Kind = g.Key,
            Amount = g.Sum(d => d.Amount) - part.Deductions.Where(p => p.Kind == g.Key).Sum(p => p.Amount),
        }).ToList();

        return whole with
        {
            Gross = whole.Gross - part.Gross,
            Taxes = taxes,
            Deductions = deductions,
            EmployerHsa = whole.EmployerHsa - part.EmployerHsa,
            OvertimePay = whole.OvertimePay - part.OvertimePay,
            FutaSubject = whole.FutaSubject - part.FutaSubject,
            UnemploymentSubject = whole.UnemploymentSubject - part.UnemploymentSubject,
            TaxedTips = whole.TaxedTips - part.TaxedTips,
            UntaxedTips = whole.UntaxedTips - part.UntaxedTips,
        };
    }

    /// <summary>The state whose unemployment tax the pay was under, else the state the employee works in.</summary>
    private static string UnemploymentState(IEnumerable<string> codes, string? workState) =>
        codes.FirstOrDefault(c => c.StartsWith(UnemploymentPrefix, StringComparison.Ordinal) && c.Length > UnemploymentPrefix.Length)
            ?[UnemploymentPrefix.Length..] ?? workState ?? string.Empty;

    /// <summary>Pay FUTA applies to before its wage base, which Form 940 needs because a run's FUTA line stops at the base.</summary>
    private static decimal FutaSubjectWages(decimal gross, UsPayLine us, UsDeductionRules? rules)
    {
        if (!us.Taxes.Any(t => t.Code == Futa))
            return 0m;

        var lowering = us.Deductions
            .Where(d => rules != null && UsDeductionCalculator.Lowers(rules, null, d.Kind, UsTaxKind.Futa))
            .Sum(d => d.Amount);
        return Math.Max(0m, gross - lowering);
    }

    /// <summary>Pay a state's unemployment tax applies to before its wage base, which the state's wage report shows as total subject wages.</summary>
    private static decimal UnemploymentSubjectWages(decimal gross, UsPayLine us, UsDeductionRules? rules, UsStateRates? state)
    {
        var lowering = us.Deductions
            .Where(d => rules != null && UsDeductionCalculator.Lowers(rules, state, d.Kind, UsTaxKind.Unemployment))
            .Sum(d => d.Amount);
        return Math.Max(0m, gross - lowering);
    }

    /// <summary>Approved runs count, but not a reversal; a voided original is no longer approved, so a void takes its pay off the forms.</summary>
    private static bool Counts(PayRun run) =>
        run.Status == PayRunStatus.Approved && string.IsNullOrEmpty(run.VoidsPayRunId);

    /// <summary>The taxable wages a blank earlier cell stands for, held to the Social Security or state unemployment wage base, where a form's taxable wages stop.</summary>
    private static decimal EarlierFormWages(EarlierThisYear earlier, UsTaxAmount amount, UsEmployee? us, UsPayrollRateTable? edition)
    {
        var wages = UsYearToDate.EarlierWages(earlier, amount, us, edition);
        var wageBase = amount.Code == SocialSecurity ? edition?.Federal.SocialSecurity.WageBase ?? 0m
            : amount.Code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal)
                ? UsYearToDate.EarlierState(edition, amount.Code[UnemploymentPrefix.Length..], earlier.PaidThrough)?.Unemployment.WageBase ?? 0m
                : 0m;
        return wageBase > 0m ? Math.Min(wages, wageBase) : wages;
    }

    private static UsTaxLine EarlierTax(EarlierThisYear earlier, UsTaxAmount amount, UsEmployee? us, IUsLocalAreaSource areas, UsPayrollRateTable? edition)
    {
        var code = amount.Code;
        var area = code.StartsWith(LocalPrefix, StringComparison.Ordinal) ? areas.Find(code[LocalPrefix.Length..]) : null;
        var program = code.StartsWith(ProgramPrefix, StringComparison.Ordinal) ? EarlierProgram(edition, code, earlier.PaidThrough) : null;
        var unemployment = code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal);
        var (tipWages, uncollected) = EarlierTips(earlier, code, us);

        return new UsTaxLine
        {
            Code = code,
            Name = area?.Name ?? program?.Name ?? string.Empty,
            AgencyId = area != null ? LocalPrefix + area.CollectorId
                : program != null ? program.Agency.Id
                : code.StartsWith(StatePrefix, StringComparison.Ordinal) || unemployment ? code
                : code is UsTaxCodes.Federal or UsTaxCodes.SocialSecurity or UsTaxCodes.Medicare or Futa ? IrsAgencyId

                // A local area or program the tables no longer have can't be matched to its agency, and its tax was never the IRS's.
                : string.Empty,
            AgencyName = area?.CollectorName ?? program?.Agency.Name ?? string.Empty,
            TaxableWages = amount.TaxableWages,
            Employee = earlier.EmployeeShare(amount),
            Employer = earlier.EmployerShare(amount),
            TipWages = tipWages,

            // The earlier payroll already wrote this off, so no later pay collects it and codes A and B and 941 line 9 count it once.
            TipShortfall = uncollected,
            WrittenOff = uncollected,
        };
    }

    /// <summary>The earlier Social Security tips and the tax on tips never collected that belong on a Social Security or Medicare row, none for an employee exempt from both taxes.</summary>
    private static (decimal TipWages, decimal Uncollected) EarlierTips(EarlierThisYear earlier, string code, UsEmployee? us) =>
        us?.ExemptFromSocialSecurityAndMedicare == true ? (0m, 0m) : code switch
        {
            SocialSecurity => (UsYearToDate.EarlierSocialSecurityTips(earlier, us), earlier.UsUncollectedSocialSecurity),
            Medicare => (0m, earlier.UsUncollectedMedicare),
            _ => (0m, 0m),
        };

    /// <summary>The state program a code names, from the state's rates on the date or else any version of the state in the edition.</summary>
    private static UsProgramRates? EarlierProgram(UsPayrollRateTable? edition, string code, DateTime paidThrough)
    {
        var parts = code[ProgramPrefix.Length..].Split(':', 2);
        if (edition == null || parts.Length < 2)
            return null;

        bool Named(UsProgramRates p) => string.Equals(p.Code, parts[1], StringComparison.OrdinalIgnoreCase);
        return edition.StateFor(parts[0], paidThrough)?.Programs.FirstOrDefault(Named)
               ?? edition.States.GetValueOrDefault(parts[0])?.SelectMany(v => v.Programs).FirstOrDefault(Named);
    }

    private static int QuarterOf(DateTime date) => (date.Month - 1) / 3 + 1;

    /// <summary>How many employees were paid for the pay period that includes <paramref name="day"/>, which is what 941 line 1 asks.</summary>
    private static int EmployeesPaidFor(CompanyData data, DateTime day) =>
        data.PayRuns
            .Where(r => Counts(r) && r.PeriodStart.Date <= day && day <= r.PeriodEnd.Date)
            .SelectMany(r => r.Lines)
            .Where(l => l.Us != null && l.GrossPay != 0m)
            .Select(l => l.EmployeeId)
            .Distinct(StringComparer.Ordinal)
            .Count();

    /// <summary>Each employee's year Medicare wages past the threshold, counted in the quarter they cross it, since Additional Medicare Tax starts there.</summary>
    private static decimal AdditionalMedicareWages(List<Piece> year, int quarter, decimal threshold)
    {
        decimal Over(decimal wages) => Math.Max(0m, wages - threshold);

        var total = 0m;
        foreach (var employee in year.GroupBy(p => p.EmployeeId))
        {
            var before = employee.Where(p => p.Quarter < quarter).Sum(p => p.Wages(Medicare));
            var through = before + employee.Where(p => p.Quarter == quarter).Sum(p => p.Wages(Medicare));
            total += Over(through) - Over(before);
        }

        return total;
    }

    /// <summary>What was paid to an agency for runs paid in the year, or in one quarter of it, or only the part of it that was one tax <paramref name="code"/>.</summary>
    private static decimal Deposits(CompanyData data, string agencyId, int year, int? quarter = null, string? code = null)
    {
        // A voided run's payment was still made, so voided originals count here; only reversals are left out.
        var paidRuns = data.PayRuns
            .Where(r => r.Status is PayRunStatus.Approved or PayRunStatus.Void && string.IsNullOrEmpty(r.VoidsPayRunId))
            .Select(r => (Run: r, ExpenseId: r.UsRemittanceExpenseIds?.GetValueOrDefault(agencyId)))
            .Where(p => !string.IsNullOrEmpty(p.ExpenseId))
            .GroupBy(p => p.ExpenseId!, StringComparer.Ordinal);

        var total = 0m;
        foreach (var payment in paidRuns)
        {
            if (data.Expenses.FirstOrDefault(e => e.Id == payment.Key) is not { } expense)
                continue;

            var runs = payment
                .Select(p => (p.Run, Tax: AgencyTax(p.Run, agencyId)))
                .OrderBy(r => r.Run.PayDate)
                .ThenBy(r => r.Run.Id, StringComparer.Ordinal)
                .ToList();
            var whole = runs.Sum(r => r.Tax);

            // Shares are rounded from the running total, so together they come to the payment to the cent.
            decimal PaidThrough(int count, decimal tax) =>
                Round(expense.Total * (whole == 0m ? count / (decimal)runs.Count : tax / whole));

            var before = 0m;
            for (var i = 0; i < runs.Count; i++)
            {
                var share = PaidThrough(i + 1, before + runs[i].Tax) - PaidThrough(i, before);
                before += runs[i].Tax;

                var date = runs[i].Run.PayDate;
                if (date.Year != year || (quarter is not null && QuarterOf(date) != quarter))
                    continue;

                total += code is null || runs[i].Tax == 0m ? share : Round(share * CodeTax(runs[i].Run, code) / runs[i].Tax);
            }
        }

        return total;
    }

    private static decimal CodeTax(PayRun run, string code) =>
        run.Lines.Where(l => l.Us != null).SelectMany(l => l.Us!.Taxes).Where(t => t.Code == code).Sum(t => t.Employee + t.Employer);

    /// <summary>A run's tax for one agency, employee and employer shares together; FUTA is paid apart from the IRS deposit.</summary>
    private static decimal AgencyTax(PayRun run, string agencyId) =>
        run.Lines
            .Where(l => l.Us != null)
            .SelectMany(l => l.Us!.Taxes)
            .Where(t => t.AgencyId == agencyId && !(agencyId == IrsAgencyId && t.Code == Futa))
            .Sum(t => t.Employee + t.Employer);

    private static string StateAccount(UsPayrollSetup? setup, string state) =>
        setup?.States.FirstOrDefault(s => string.Equals(s.State, state, StringComparison.OrdinalIgnoreCase))
            ?.WithholdingAccountNumber ?? string.Empty;

    private static string AreaName(string code, IEnumerable<UsTaxLine> lines, IUsLocalAreaSource areas) =>
        lines.Select(t => t.Name).FirstOrDefault(n => n.Length > 0)
        ?? areas.Find(code[LocalPrefix.Length..])?.Name
        ?? code[LocalPrefix.Length..];

    private static string GoneLabel(CompanyData data, UsFormKind form, string key, IUsLocalAreaSource areas)
    {
        if (form == UsFormKind.W2)
        {
            var at = key.IndexOf(W2BoxSeparator);
            var employeeId = at < 0 ? key : key[..at];
            return data.Employees.FirstOrDefault(e => e.Id == employeeId)?.Name ?? employeeId;
        }

        if (form == UsFormKind.Local)
        {
            var areaId = key.Split(' ')[0];
            return areas.Find(areaId)?.Name ?? areaId;
        }

        if (form is UsFormKind.StateWithholding or UsFormKind.StateUnemployment)
        {
            var line = key[(key.IndexOf(W2BoxSeparator) + 1)..];
            return line.StartsWith(ProgramPrefix, StringComparison.Ordinal) ? Box14Label(line.Split(' ')[0]) : StateLabel(line);
        }

        return form switch
        {
            UsFormKind.Form941 => Form941Label(key),
            UsFormKind.Form944 => Form944Label(key),
            UsFormKind.Form940 => Form940Label(key),
            _ => StateLabel(key),
        };
    }

    private static bool Matches(UsFiledForm filed, UsFormKind form, int year, int? quarter, string? jurisdiction) =>
        filed.Form == form && filed.Year == year && filed.Quarter == quarter
        && string.Equals(filed.Jurisdiction ?? string.Empty, jurisdiction ?? string.Empty, StringComparison.Ordinal);

    private static UsFormLine Form941Line(string line, decimal amount) => new(line, Form941Label(line), amount);

    private static UsFormLine Form944Line(string line, decimal amount) => new(line, Form944Label(line), amount);

    private static UsFormLine Form940Line(string line, decimal amount) => new(line, Form940Label(line), amount);

    private static UsFormLine StateLine(string line, decimal amount) => new(line, StateLabel(line), amount);

    private static string Form941Label(string line) => line switch
    {
        "1" => "Number of employees who received pay",
        "2" => "Wages, tips, and other compensation",
        "3" => "Federal income tax withheld",
        "5a wages" => "Taxable social security wages",
        "5a" => "Social security tax",
        "5b wages" => "Taxable social security tips",
        "5b" => "Social security tax on tips",
        "5c wages" => "Taxable Medicare wages and tips",
        "5c" => "Medicare tax",
        "5d wages" => "Wages subject to Additional Medicare Tax withholding",
        "5d" => "Additional Medicare Tax",
        "6" => "Total taxes before adjustments",
        "7" => "Current quarter's adjustment for fractions of cents",
        "9" => "Current quarter's adjustments for tips and group-term life insurance",
        "10" => "Total taxes after adjustments",
        "12" => "Total taxes after adjustments and nonrefundable credits",
        "13" => "Total deposits for this quarter",
        "16 month 1" => "Tax liability: Month 1",
        "16 month 2" => "Tax liability: Month 2",
        "16 month 3" => "Tax liability: Month 3",
        "16 total" => "Total liability for quarter",
        _ => line,
    };

    private static string Form944Label(string line) => line switch
    {
        "1" => "Wages, tips, and other compensation",
        "2" => "Federal income tax withheld",
        "4a wages" => "Taxable social security wages",
        "4a" => "Social security tax",
        "4b wages" => "Taxable social security tips",
        "4b" => "Social security tax on tips",
        "4c wages" => "Taxable Medicare wages and tips",
        "4c" => "Medicare tax",
        "4d wages" => "Wages subject to Additional Medicare Tax withholding",
        "4d" => "Additional Medicare Tax",
        "4e" => "Total social security and Medicare taxes",
        "5" => "Total taxes before adjustments",
        "6" => "Current year's adjustments",
        "7" => "Total taxes after adjustments",
        "9" => "Total taxes after adjustments and nonrefundable credits",
        "10" => "Total deposits for this year",
        "13a" => "Tax liability: January",
        "13b" => "Tax liability: February",
        "13c" => "Tax liability: March",
        "13d" => "Tax liability: April",
        "13e" => "Tax liability: May",
        "13f" => "Tax liability: June",
        "13g" => "Tax liability: July",
        "13h" => "Tax liability: August",
        "13i" => "Tax liability: September",
        "13j" => "Tax liability: October",
        "13k" => "Tax liability: November",
        "13l" => "Tax liability: December",
        "13m" => "Total liability for year",
        _ => line,
    };

    private static string Form940Label(string line) => line switch
    {
        "3" => "Total payments to all employees",
        "4" => "Payments exempt from FUTA tax",
        "5" => "Total of payments made to each employee in excess of $7,000",
        "6" => "Subtotal of exempt and excess payments",
        "7" => "Total taxable FUTA wages",
        "8" => "FUTA tax before adjustments",
        "11" => "Credit reduction from Schedule A",
        "12" => "Total FUTA tax after adjustments",
        "16a" => "FUTA tax liability: 1st quarter (January 1 to March 31)",
        "16b" => "FUTA tax liability: 2nd quarter (April 1 to June 30)",
        "16c" => "FUTA tax liability: 3rd quarter (July 1 to September 30)",
        "16d" => "FUTA tax liability: 4th quarter (October 1 to December 31)",
        "17" => "Total tax liability for the year",
        _ => line,
    };

    private static string StateLabel(string line) => line switch
    {
        "withholding gross" => "Gross wages",
        "withholding wages" => "Wages subject to state income tax",
        "withholding tax" => "State income tax withheld",
        "withholding tips" => "Total tips, cash and card",
        TippedEmployeesLine => "Number of tipped employees",
        "withholding paid" => "State income tax paid to the state",
        "unemployment gross" => "Total subject wages, before the wage base",
        "unemployment wages" => "Wages subject to unemployment tax",
        "unemployment tax" => "Unemployment tax",
        "unemployment employee tax" => "Unemployment tax withheld from pay",
        _ => line,
    };

    /// <summary>The edition covering the period's last day, else any edition of that year, since federal rates and wage bases hold for a calendar year.</summary>
    private static UsPayrollRateTable? EditionFor(UsPayrollRateService? rates, int year, DateTime periodEnd)
    {
        var service = rates ?? UsPayrollRateService.Shared;
        return new[] { periodEnd, new DateTime(year, 12, 31), new DateTime(year, 1, 1) }
            .Select(service.GetForDate)
            .FirstOrDefault(t => t != null);
    }

    // A year with no edition at all has no rates to apply, so its tax lines come to nothing rather than guessing another year's.
    private static UsFederalRates FederalFor(UsPayrollRateService? rates, int year, DateTime periodEnd) =>
        EditionFor(rates, year, periodEnd)?.Federal ?? new UsFederalRates();

    private static IUsLocalAreaSource Areas(UsPayrollRateService? rates, int year)
    {
        var service = rates ?? UsPayrollRateService.Shared;
        return new EditionLocalAreas(service, EditionFor(service, year, new DateTime(year, 12, 31))?.EffectiveFrom ?? new DateTime(year, 12, 31));
    }

    /// <summary>The employee's and the employer's share together, which is how Forms 941 and 944 charge Social Security and Medicare.</summary>
    private static decimal BothShares(decimal rate) => rate * 2m;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
