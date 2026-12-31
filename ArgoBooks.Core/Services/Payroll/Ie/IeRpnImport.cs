using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using RpnImportRecord = ArgoBooks.Core.Models.Payroll.Ie.IeRpnImport;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What changed between an RPN and the one it replaces, as the RPN window's Change column names it.</summary>
public enum IeRpnChange { Same, FirstRpn, NewCredits, NewCutOff, NewBasis, NewLpt, NewPrsiClass, NewUsc, NewEarlierPay, Emergency }

/// <summary>Why an RPN import stopped before changing anything.</summary>
public enum IeRpnImportStopKind { Xml, Unreadable, NoEmployerNumber, OtherEmployer, OtherTaxYear }

/// <summary>An RPN import that stopped, with the English sentence and its arguments.</summary>
public sealed record IeRpnImportStop(IeRpnImportStopKind Kind, string Sentence, IReadOnlyList<object> Args);

public enum IeRpnImportNoteKind { PpsnMoved, NotInCompany, OtherEmploymentId, TwoEmployments, Older, Ceased, Emergency, RevenueError }

/// <summary>A line under the RPN table: an English sentence, its arguments (names, masked PPSNs, dates), and the employee it is about when there is one.</summary>
public sealed record IeRpnImportNote(IeRpnImportNoteKind Kind, string? EmployeeId, string Sentence, IReadOnlyList<object> Args);

/// <summary>One employee's row in the RPN table, with the full PPSN for the window to mask.</summary>
/// <param name="Rpn">The RPN in force; null puts the employee on emergency tax.</param>
/// <param name="Previous">The RPN it replaced, which the Change column compares with.</param>
/// <param name="EmergencyReason">Why the employee pays emergency tax; null when they don't.</param>
public sealed record IeRpnRow(string EmployeeId, string Name, string Ppsn, IeRpn? Rpn, IeRpn? Previous, IReadOnlyList<IeRpnChange> Changes, IeEmergencyReason? EmergencyReason)
{
    public bool Found => Rpn != null;
}

/// <summary>An RPN file read and matched to the company, before anything is changed.</summary>
public sealed record IeRpnImportResult(string FileName, DateTime ImportedAt, int TaxYear)
{
    /// <summary>Why the import stopped; null when it can be applied.</summary>
    public IeRpnImportStop? Stop { get; init; }

    public string EmployerName { get; init; } = string.Empty;

    /// <summary>The rows the file changes, in the company's employee order.</summary>
    public IReadOnlyList<IeRpnRow> Rows { get; init; } = [];

    public IReadOnlyList<IeRpnImportNote> Notes { get; init; } = [];

    /// <summary>The RPNs the file held.</summary>
    public int RpnCount { get; init; }

    public int Matched { get; init; }

    /// <summary>The employees Revenue returned no RPN for.</summary>
    public int NotFound { get; init; }

    /// <summary>The RPNs no employee matched, or older than the one already held.</summary>
    public int Skipped { get; init; }

    internal IReadOnlyList<IeRpnUpdate> Updates { get; init; } = [];
}

internal sealed record IeRpnUpdate(Employee Employee, string Ppsn, IeRpn? Rpn, IeRpn? PreviousRpn);

/// <summary>An applied RPN import, which can be taken back and put back.</summary>
public sealed class IeRpnImportApplied
{
    private readonly CompanyData _data;
    private readonly bool _hadRecords;
    private readonly IReadOnlyList<(Employee Employee, RpnState Before, RpnState After)> _changes;

    internal IeRpnImportApplied(CompanyData data, RpnImportRecord record, IReadOnlyList<(Employee, RpnState, RpnState)> changes, bool hadRecords)
    {
        _data = data;
        Record = record;
        _changes = changes;
        _hadRecords = hadRecords;
    }

    /// <summary>The import as the filing records log it.</summary>
    public RpnImportRecord Record { get; }

    public void Undo()
    {
        foreach ((Employee employee, RpnState before, _) in _changes)
            before.Set(employee.Ie!);

        if (_data.IePayrollFilings is { } records)
        {
            records.RpnImports.Remove(Record);
            if (records.IsEmpty && !_hadRecords)
                _data.IePayrollFilings = null;
        }
    }

    public void Redo()
    {
        foreach ((Employee employee, _, RpnState after) in _changes)
            after.Set(employee.Ie!);

        IePayrollFilingRecords records = _data.IePayrollFilings ??= new IePayrollFilingRecords();
        if (!records.RpnImports.Contains(Record))
            records.RpnImports.Add(Record);
    }

    internal sealed record RpnState(string Ppsn, IeRpn? Rpn, IeRpn? PreviousRpn)
    {
        public void Set(IeEmployee ie)
        {
            ie.Ppsn = Ppsn;
            ie.Rpn = Rpn;
            ie.PreviousRpn = PreviousRpn;
        }
    }
}

/// <summary>Reads the RPN file ROS sends back for either request, in JSON or CSV, matches it to the employees and applies it (design 5.2).</summary>
public static class IeRpnImporter
{
    public const string XmlSentence = "Choose JSON when you request RPNs in ROS.";

    public const string UnreadableSentence = "Argo Books can't read this file. Choose the RPN file ROS downloaded, in JSON or CSV.";

    public const string NoEmployerNumberSentence = "Add your employer registration number in payroll setup before importing RPNs.";

    public const string OtherEmployerSentence = "This RPN file is for employer registration number {0}, not {1}.";

    public const string OtherTaxYearSentence = "This RPN file is for {0}. Argo Books is getting RPNs for {1}.";

    public const string PpsnMovedSentence = "Revenue replaced {0}'s PPSN {1} with {2}. Argo Books now uses the new one.";

    public const string NotInCompanySentence = "Revenue sent an RPN for {0}, who isn't an employee in Argo Books. It was skipped.";

    public const string OtherEmploymentIdSentence = "Revenue's RPN for {0} is for Employment ID {1}, but Argo Books has {2}. It was skipped; check the Employment ID in the employee's details.";

    public const string TwoEmploymentsSentence = "Revenue's RPN for {0} has no Employment ID, and more than one job has that PPSN. It was skipped.";

    public const string OlderSentence = "The RPN for {0} in this file is older than the one Argo Books has, so it was skipped.";

    public const string CeasedSentence = "Revenue has {0}'s employment ending on {1}. If {0} has left, record it with Leaving.";

    public const string RevenueErrorSentence = "Revenue: {0}";

    public const string NoPpsnSentence = "{0} has no PPSN, so they pay emergency tax until they give one.";

    public const string FirstJobSentence = "Revenue has no RPN for {0}'s job yet. If it's their first job in Ireland, they add it in myAccount (PAYE Services, Add job). Until an RPN comes, they pay emergency tax.";

    public const string NoRpnReturnedSentence = "Revenue returned no RPN for {0}, so they pay emergency tax until one comes. Request RPNs again before the next pay run.";

    public const string EmergencyRpnSentence = "Revenue's RPN puts {0} on emergency tax.";

    private static readonly Dictionary<string, string[]> CsvColumns = new()
    {
        ["rpn"] = ["rpnnumber"],
        ["issue"] = ["rpnissuedate"],
        ["first"] = ["firstname"],
        ["family"] = ["familyname"],
        ["ppsn"] = ["employeeppsn"],
        ["previous"] = ["previousemployeeppsn"],
        ["employment"] = ["employmentid"],
        ["reference"] = ["employerreference"],
        ["basis"] = ["incometaxcalcbasis", "incometaxcalculationbasis"],
        ["exclusion"] = ["exclusionorder"],
        ["effective"] = ["rpneffectivedate", "effectivedate"],
        ["end"] = ["rpnenddate", "enddate"],
        ["payTax"] = ["payforincometaxtodate"],
        ["taxDeducted"] = ["incometaxdeductedtodate"],
        ["credits"] = ["yearlytaxcredit", "yearlytaxcredits"],
        ["rate1"] = ["taxrate1percent"],
        ["cut1"] = ["yearlyrate1cutoff"],
        ["rate2"] = ["taxrate2percent"],
        ["prsiExempt"] = ["employeeisexemptfromprsiinireland", "prsiexempt"],
        ["prsiClass"] = ["prsiclassandsubclass", "prsiclass"],
        ["uscStatus"] = ["uscstatus"],
        ["usc1"] = ["uscrate1percent"],
        ["uscCut1"] = ["yearlyuscrate1cutoff"],
        ["usc2"] = ["uscrate2percent"],
        ["uscCut2"] = ["yearlyuscrate2cutoff"],
        ["usc3"] = ["uscrate3percent"],
        ["uscCut3"] = ["yearlyuscrate3cutoff"],
        ["usc4"] = ["uscrate4percent"],
        ["uscCut4"] = ["yearlyuscrate4cutoff"],
        ["payUsc"] = ["payforusctodate"],
        ["uscDeducted"] = ["uscdeductedtodate"],
        ["lpt"] = ["lpttobededucted", "lpttodeduct"],
        ["statePension"] = ["statepensioncont", "statepensioncontributory"],
        ["cessation"] = ["employmentcessationdate"],
    };

    /// <summary>Reads an RPN file and works out what it changes, without changing anything.</summary>
    /// <param name="fileName">The file's name, which each RPN keeps as its source.</param>
    /// <param name="taxYear">The tax year the RPNs were asked for; a file for another year stops the import.</param>
    public static IeRpnImportResult Read(CompanyData data, string fileName, string text, int taxYear, DateTime importedAt)
    {
        var result = new IeRpnImportResult(fileName, importedAt, taxYear);
        if (IeFileText.LooksLikeXml(text))
            return result with { Stop = new IeRpnImportStop(IeRpnImportStopKind.Xml, XmlSentence, []) };

        RpnFile? file = Parse(text);
        if (file == null || file.EmployerNumber.Length == 0)
            return result with { Stop = new IeRpnImportStop(IeRpnImportStopKind.Unreadable, UnreadableSentence, []) };

        string ours = IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber);
        if (ours.Length == 0)
            return result with { Stop = new IeRpnImportStop(IeRpnImportStopKind.NoEmployerNumber, NoEmployerNumberSentence, []) };
        if (file.EmployerNumber != ours)
            return result with { Stop = new IeRpnImportStop(IeRpnImportStopKind.OtherEmployer, OtherEmployerSentence, [file.EmployerNumber, ours]) };

        int fileYear = file.TaxYear ?? file.Rpns.Select(r => r.EffectiveDate.Year).FirstOrDefault(y => y > 1, taxYear);
        int? otherYear = fileYear != taxYear ? fileYear : file.Rpns.Select(r => r.EffectiveDate.Year).Where(y => y > 1 && y != taxYear).Cast<int?>().FirstOrDefault();
        if (otherYear is { } year)
            return result with { Stop = new IeRpnImportStop(IeRpnImportStopKind.OtherTaxYear, OtherTaxYearSentence, [year, taxYear]) };

        return Match(data, file, result);
    }

    /// <summary>Puts the read RPNs on the employees and logs the import in the filing records.</summary>
    /// <exception cref="InvalidOperationException">The import stopped.</exception>
    public static IeRpnImportApplied Apply(CompanyData data, IeRpnImportResult result)
    {
        if (result.Stop != null)
            throw new InvalidOperationException("The RPN import stopped: " + result.Stop.Kind);

        var changes = result.Updates.Select(u => (u.Employee,
            new IeRpnImportApplied.RpnState(u.Employee.Ie!.Ppsn, u.Employee.Ie.Rpn, u.Employee.Ie.PreviousRpn),
            new IeRpnImportApplied.RpnState(u.Ppsn, u.Rpn?.Copy(), u.PreviousRpn))).ToList();
        var record = new RpnImportRecord
        {
            ImportedAt = result.ImportedAt,
            FileName = result.FileName,
            TaxYear = result.TaxYear,
            Rpns = result.RpnCount,
            Matched = result.Matched,
            NotFound = result.NotFound,
            Skipped = result.Skipped,
        };

        var applied = new IeRpnImportApplied(data, record, changes, data.IePayrollFilings != null);
        applied.Redo();
        return applied;
    }

    /// <summary>The RPN table for the company's current Irish employees as they stand, as the window shows it when it opens.</summary>
    public static IReadOnlyList<IeRpnRow> Rows(CompanyData data, int taxYear, DateTime today)
    {
        HashSet<string> accepted = IeRpnFiles.AcceptedLineItemIds(data);
        return [.. Current(data, today).Select(e => Row(e, IeIds.Normalize(e.Ie!.Ppsn), e.Ie.Rpn, e.Ie.PreviousRpn, taxYear,
            IeRpnFiles.HasAcceptedPayslip(data, e.Id, accepted)))];
    }

    /// <summary>The latest import, for the window's "Imported on" line and Run payroll's warning when it is older than the pay run's day.</summary>
    public static RpnImportRecord? LastImport(CompanyData data) =>
        data.IePayrollFilings?.RpnImports.OrderBy(i => i.ImportedAt).LastOrDefault();

    /// <summary>Why the employee pays emergency tax in the tax year; null when an RPN for the year says otherwise.</summary>
    public static IeEmergencyReason? EmergencyReason(CompanyData data, Employee employee, int taxYear)
    {
        if (employee.Ie is not { } ie)
            return null;
        return Reason(employee, ie.Rpn, ie.PreviousRpn, taxYear, IeRpnFiles.HasAcceptedPayslip(data, employee.Id));
    }

    /// <summary>The Change column: each way the RPN differs from the one it replaced, or Same.</summary>
    public static IReadOnlyList<IeRpnChange> Changes(IeRpn? previous, IeRpn? current)
    {
        if (current == null)
            return [IeRpnChange.Emergency];
        if (previous == null)
            return [IeRpnChange.FirstRpn];

        var changes = new List<IeRpnChange>();
        if (previous.YearlyTaxCredits != current.YearlyTaxCredits)
            changes.Add(IeRpnChange.NewCredits);
        if (!SameBands(previous.TaxRates, current.TaxRates))
            changes.Add(IeRpnChange.NewCutOff);
        if (previous.Basis != current.Basis || previous.ExclusionOrder != current.ExclusionOrder)
            changes.Add(IeRpnChange.NewBasis);
        if (previous.LptToDeduct != current.LptToDeduct)
            changes.Add(IeRpnChange.NewLpt);
        if (!string.Equals(previous.PrsiClass ?? string.Empty, current.PrsiClass ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            || previous.PrsiExempt != current.PrsiExempt || previous.StatePensionContributory != current.StatePensionContributory)
            changes.Add(IeRpnChange.NewPrsiClass);
        if (previous.UscStatus != current.UscStatus || !SameBands(previous.UscRates, current.UscRates))
            changes.Add(IeRpnChange.NewUsc);
        if (previous.PayForIncomeTaxToDate != current.PayForIncomeTaxToDate || previous.IncomeTaxDeductedToDate != current.IncomeTaxDeductedToDate
            || previous.PayForUscToDate != current.PayForUscToDate || previous.UscDeductedToDate != current.UscDeductedToDate)
            changes.Add(IeRpnChange.NewEarlierPay);

        return changes.Count == 0 ? [IeRpnChange.Same] : changes;
    }

    /// <summary>The English label the Change column shows.</summary>
    public static string Label(IeRpnChange change) => change switch
    {
        IeRpnChange.Same => "Same",
        IeRpnChange.FirstRpn => "First RPN",
        IeRpnChange.NewCredits => "New credits",
        IeRpnChange.NewCutOff => "New cut-off",
        IeRpnChange.NewBasis => "New basis",
        IeRpnChange.NewLpt => "New LPT",
        IeRpnChange.NewPrsiClass => "New PRSI class",
        IeRpnChange.NewUsc => "New USC",
        IeRpnChange.NewEarlierPay => "New pay from earlier jobs",
        IeRpnChange.Emergency => "Emergency",
        _ => change.ToString(),
    };

    /// <summary>The English sentence that explains an emergency reason, with {0} for the employee's name.</summary>
    public static string Sentence(IeEmergencyReason reason) => reason switch
    {
        IeEmergencyReason.NoPpsn => NoPpsnSentence,
        IeEmergencyReason.FirstJobNotRegistered => FirstJobSentence,
        IeEmergencyReason.NoRpnReturned => NoRpnReturnedSentence,
        IeEmergencyReason.EmergencyRpn => EmergencyRpnSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };

    internal static IeEmergencyReason? Reason(Employee employee, IeRpn? rpn, IeRpn? previous, int taxYear, bool hasPayslip)
    {
        IeEmployee ie = employee.Ie!;
        if (IeIds.Normalize(ie.Ppsn).Length == 0)
            return IeEmergencyReason.NoPpsn;
        if (rpn != null && rpn.TaxYear == taxYear)
            return rpn.Basis == IeTaxBasis.Emergency ? IeEmergencyReason.EmergencyRpn : null;

        bool known = rpn != null || previous != null || hasPayslip || ie.EarlierIn(taxYear) != null
                     || employee.StartDate is { } start && start.Date < new DateTime(taxYear, 1, 1);
        return known ? IeEmergencyReason.NoRpnReturned : IeEmergencyReason.FirstJobNotRegistered;
    }

    private static IeRpnImportResult Match(CompanyData data, RpnFile file, IeRpnImportResult result)
    {
        List<Employee> irish = [.. data.Employees.Where(e => e.Ie != null)];
        HashSet<string> accepted = IeRpnFiles.AcceptedLineItemIds(data);
        var updates = new Dictionary<Employee, IeRpnUpdate>(ReferenceEqualityComparer.Instance);
        var notes = new List<IeRpnImportNote>();
        int skipped = 0;

        foreach (IeRpn rpn in file.Rpns.OrderBy(r => r.IssueDate).ThenBy(r => NumberOf(r.RpnNumber)))
        {
            rpn.TaxYear = result.TaxYear;
            rpn.ImportedAt = result.ImportedAt;
            rpn.SourceFileName = result.FileName;
            string rpnName = $"{rpn.FirstName} {rpn.FamilyName}".Trim();

            Found found = Find(irish, rpn.Ppsn, rpn.EmploymentId, data, accepted);
            bool moved = false;
            if (found.Employee == null && rpn.PreviousPpsn is { Length: > 0 } old)
            {
                Found byOld = Find(irish, old, rpn.EmploymentId, data, accepted);
                if (byOld.Employee != null)
                {
                    found = byOld;
                    moved = true;
                }
            }

            if (found.Employee is not { } employee)
            {
                skipped++;
                notes.Add(found.Kind switch
                {
                    FoundKind.OtherEmploymentId => new IeRpnImportNote(IeRpnImportNoteKind.OtherEmploymentId, found.Candidate!.Id, OtherEmploymentIdSentence,
                        [IeRpnFiles.NameOf(found.Candidate), rpn.EmploymentId ?? string.Empty, found.Candidate.Ie!.EmploymentId]),
                    FoundKind.TwoEmployments => new IeRpnImportNote(IeRpnImportNoteKind.TwoEmployments, null, TwoEmploymentsSentence, [rpnName]),
                    _ => new IeRpnImportNote(IeRpnImportNoteKind.NotInCompany, null, NotInCompanySentence, [rpnName]),
                });
                continue;
            }

            IeEmployee ie = employee.Ie!;
            string name = IeRpnFiles.NameOf(employee);
            bool updated = updates.TryGetValue(employee, out IeRpnUpdate? earlier);
            IeRpn? current = updated ? earlier!.Rpn : ie.Rpn;
            IeRpn? kept = updated ? earlier!.PreviousRpn : ie.PreviousRpn;
            if (current != null && current.TaxYear == rpn.TaxYear && IsOlder(rpn, current))
            {
                skipped++;
                notes.Add(new IeRpnImportNote(IeRpnImportNoteKind.Older, employee.Id, OlderSentence, [name]));
                continue;
            }

            string ppsn = moved ? rpn.Ppsn : updated ? earlier!.Ppsn : ie.Ppsn;
            updates[employee] = new IeRpnUpdate(employee, ppsn, rpn, updated ? kept : ie.Rpn);

            if (moved)
                notes.Add(new IeRpnImportNote(IeRpnImportNoteKind.PpsnMoved, employee.Id, PpsnMovedSentence, [name, IeIds.MaskPpsn(rpn.PreviousPpsn), IeIds.MaskPpsn(rpn.Ppsn)]));
            if (rpn.EmploymentCessationDate is { } ceased && ie.Leaving?.LastDay.Date != ceased.Date)
                notes.Add(new IeRpnImportNote(IeRpnImportNoteKind.Ceased, employee.Id, CeasedSentence, [name, ceased]));
        }

        foreach ((string ppsn, string? employmentId) in file.NoRpns)
        {
            if (Find(irish, ppsn, employmentId, data, accepted).Employee is not { } employee)
                continue;
            if (updates.TryGetValue(employee, out IeRpnUpdate? came) && came.Rpn != null)
                continue;

            IeEmployee ie = employee.Ie!;
            updates[employee] = new IeRpnUpdate(employee, came?.Ppsn ?? ie.Ppsn, null, came?.PreviousRpn ?? ie.Rpn ?? ie.PreviousRpn);
        }

        notes.AddRange(file.Errors.Select(e => new IeRpnImportNote(IeRpnImportNoteKind.RevenueError, null, RevenueErrorSentence, [e])));

        var rows = new List<IeRpnRow>();
        foreach (Employee employee in irish.Where(updates.ContainsKey))
        {
            IeRpnUpdate update = updates[employee];
            rows.Add(Row(employee, IeIds.Normalize(update.Ppsn), update.Rpn, update.PreviousRpn, result.TaxYear, IeRpnFiles.HasAcceptedPayslip(data, employee.Id, accepted)));
        }

        foreach (Employee employee in Current(data, result.ImportedAt))
        {
            (IeRpn? rpn, IeRpn? previous) = updates.TryGetValue(employee, out IeRpnUpdate? update)
                ? (update.Rpn, update.PreviousRpn)
                : (employee.Ie!.Rpn, employee.Ie.PreviousRpn);
            if (Reason(employee, rpn, previous, result.TaxYear, IeRpnFiles.HasAcceptedPayslip(data, employee.Id, accepted)) is { } reason)
                notes.Add(new IeRpnImportNote(IeRpnImportNoteKind.Emergency, employee.Id, Sentence(reason), [IeRpnFiles.NameOf(employee)]));
        }

        return result with
        {
            EmployerName = file.EmployerName,
            Rows = rows,
            Notes = notes,
            RpnCount = file.Rpns.Count,
            Matched = updates.Values.Count(u => u.Rpn != null),
            NotFound = file.NoRpns.Count,
            Skipped = skipped,
            Updates = [.. irish.Where(updates.ContainsKey).Select(e => updates[e])],
        };
    }

    private static IeRpnRow Row(Employee employee, string ppsn, IeRpn? rpn, IeRpn? previous, int taxYear, bool hasPayslip) =>
        new(employee.Id, IeRpnFiles.NameOf(employee), ppsn, rpn, previous, Changes(previous, rpn), Reason(employee, rpn, previous, taxYear, hasPayslip));

    private static IEnumerable<Employee> Current(CompanyData data, DateTime day) =>
        data.Employees.Where(e => e.Ie != null && !e.IsArchived && ((e.Ie.Leaving?.LastDay ?? e.EndDate) is not { } last || last.Date >= day.Date));

    private enum FoundKind { Found, None, OtherEmploymentId, TwoEmployments }

    private sealed record Found(Employee? Employee, FoundKind Kind, Employee? Candidate = null);

    // An RPN carries no Employment ID until Revenue has a payslip for the job, so the PPSN alone has to do until then.
    private static Found Find(List<Employee> irish, string ppsn, string? employmentId, CompanyData data, HashSet<string> accepted)
    {
        if (ppsn.Length == 0)
            return new Found(null, FoundKind.None);

        List<Employee> same = [.. irish.Where(e => IeIds.Normalize(e.Ie!.Ppsn) == ppsn).OrderBy(e => e.IsArchived)];
        if (same.Count == 0)
            return new Found(null, FoundKind.None);

        if (employmentId is { Length: > 0 })
        {
            Employee? exact = same.FirstOrDefault(e => string.Equals(e.Ie!.EmploymentId.Trim(), employmentId, StringComparison.Ordinal));
            return exact != null ? new Found(exact, FoundKind.Found) : new Found(null, FoundKind.OtherEmploymentId, same[0]);
        }

        if (same.Count == 1)
            return new Found(same[0], FoundKind.Found);

        List<Employee> unsent = [.. same.Where(e => !IeRpnFiles.HasAcceptedPayslip(data, e.Id, accepted))];
        return unsent.Count == 1 ? new Found(unsent[0], FoundKind.Found) : new Found(null, FoundKind.TwoEmployments);
    }

    private static bool IsOlder(IeRpn rpn, IeRpn held) =>
        rpn.IssueDate < held.IssueDate || rpn.IssueDate == held.IssueDate && NumberOf(rpn.RpnNumber) < NumberOf(held.RpnNumber);

    private static long NumberOf(string rpnNumber) =>
        long.TryParse(rpnNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? number : 0;

    private static bool SameBands(List<IeRateBand> a, List<IeRateBand> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Rate == p.Second.Rate && p.First.YearlyCutOff == p.Second.YearlyCutOff);

    private sealed record RpnFile(string EmployerName, string EmployerNumber, int? TaxYear, List<IeRpn> Rpns, List<(string Ppsn, string? EmploymentId)> NoRpns, List<string> Errors);

    private static RpnFile? Parse(string text)
    {
        try
        {
            return IeFileText.LooksLikeJson(text) ? ParseJson(text) : ParseCsv(text);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static RpnFile? ParseJson(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        JsonElement? found = Body(document.RootElement);
        if (found is not { } body)
            return null;

        List<IeRpn> rpns = [.. IeFileText.Array(body, "rpns").Select(JsonRpn)];
        var none = IeFileText.Array(body, "noRPNs")
            .Select(e => (IeIds.Normalize(IeFileText.Text(e, "employeePpsn")), Blank(IeFileText.Text(e, "employmentID"))))
            .ToList();
        List<string> errors = [.. IeFileText.Array(body, "validationErrors")
            .Select(e => string.Join(" ", new[] { IeFileText.Text(e, "code"), IeFileText.Text(e, "description") }.Where(s => !string.IsNullOrWhiteSpace(s))))];
        int? year = IeFileText.Number(body, "taxYear") is { } y ? (int)y : null;
        return new RpnFile(IeFileText.Text(body, "employerName") ?? string.Empty, IeIds.Normalize(IeFileText.Text(body, "employerRegistrationNumber")), year, rpns, none, errors);
    }

    // The RPN response may sit at the top of the file or one level down, under a wrapper ROS adds.
    private static JsonElement? Body(JsonElement root)
    {
        static bool IsBody(JsonElement e) =>
            IeFileText.Property(e, "rpns") != null || IeFileText.Property(e, "noRPNs") != null || IeFileText.Property(e, "employerRegistrationNumber") != null;

        if (root.ValueKind != JsonValueKind.Object)
            return null;
        if (IsBody(root))
            return root;
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object && IsBody(property.Value))
                return property.Value;
        }
        return null;
    }

    private static IeRpn JsonRpn(JsonElement e)
    {
        JsonElement id = IeFileText.Property(e, "employeeID") ?? default;
        JsonElement name = IeFileText.Property(e, "name") ?? default;
        return new IeRpn
        {
            RpnNumber = IeFileText.Text(e, "rpnNumber")?.Trim() ?? string.Empty,
            Ppsn = IeIds.Normalize(IeFileText.Text(id, "employeePpsn")),
            EmploymentId = Blank(IeFileText.Text(id, "employmentID")),
            EmployerReference = Blank(IeFileText.Text(e, "employerReference")),
            FirstName = IeFileText.Text(name, "firstName")?.Trim() ?? string.Empty,
            FamilyName = IeFileText.Text(name, "familyName")?.Trim() ?? string.Empty,
            PreviousPpsn = Blank(IeIds.Normalize(IeFileText.Text(e, "previousEmployeePPSN"))),
            EffectiveDate = IeFileText.ParseDate(IeFileText.Text(e, "effectiveDate")) ?? default,
            EndDate = IeFileText.ParseDate(IeFileText.Text(e, "endDate")),
            IssueDate = IeFileText.ParseDate(IeFileText.Text(e, "rpnIssueDate")) ?? default,
            EmploymentCessationDate = IeFileText.ParseDate(IeFileText.Text(e, "employmentCessationDate")),
            Basis = BasisOf(IeFileText.Text(e, "incomeTaxCalculationBasis")),
            ExclusionOrder = IeFileText.Bool(e, "exclusionOrder"),
            StatePensionContributory = IeFileText.Bool(e, "statePensionCont"),
            YearlyTaxCredits = IeFileText.Number(e, "yearlyTaxCredits") ?? 0m,
            TaxRates = JsonBands(e, "taxRates", "taxRatePercent", "yearlyRateCutOff"),
            PayForIncomeTaxToDate = IeFileText.Number(e, "payForIncomeTaxToDate") ?? 0m,
            IncomeTaxDeductedToDate = IeFileText.Number(e, "incomeTaxDeductedToDate") ?? 0m,
            UscStatus = UscOf(IeFileText.Text(e, "uscStatus")),
            UscRates = JsonBands(e, "uscRates", "uscRatePercent", "yearlyUSCRateCutOff"),
            PayForUscToDate = IeFileText.Number(e, "payForUSCToDate") ?? 0m,
            UscDeductedToDate = IeFileText.Number(e, "uscDeductedToDate") ?? 0m,
            LptToDeduct = IeFileText.Number(e, "lptToDeduct") ?? 0m,
            PrsiExempt = IeFileText.Bool(e, "prsiExempt"),
            PrsiClass = Blank(IeFileText.Text(e, "prsiClass")),
        };
    }

    private static List<IeRateBand> JsonBands(JsonElement rpn, string list, string rate, string cutOff) =>
        [.. IeFileText.Array(rpn, list)
            .Where(b => IeFileText.Number(b, rate) != null)
            .OrderBy(b => IeFileText.Number(b, "index") ?? 0m)
            .Select(b => new IeRateBand { Rate = IeFileText.Number(b, rate)!.Value, YearlyCutOff = IeFileText.Number(b, cutOff) })];

    // ROS's CSV has a header block, an optional blank line, then a row of column names and one row a person.
    private static RpnFile? ParseCsv(string text)
    {
        List<List<string>> rows = IeFileText.CsvRows(text);
        int header = rows.FindIndex(r => r.Count > 0 && IeFileText.HeadingKey(r[0]) == "employername");
        int columnsAt = rows.FindIndex(Math.Max(header, 0), r => r.Count > 0 && IeFileText.HeadingKey(r[0]) == "rpnnumber");
        if (header < 0 || columnsAt < 0)
            return null;

        List<string> names = rows[header];
        List<string> values = rows.Skip(header + 1).Take(columnsAt - header - 1).FirstOrDefault(r => !IsBlank(r)) ?? [];
        string Head(string key)
        {
            int at = names.FindIndex(n => IeFileText.HeadingKey(n) == key);
            return at >= 0 && at < values.Count ? values[at].Trim() : string.Empty;
        }

        Dictionary<string, int> columns = [];
        List<string> headings = rows[columnsAt];
        foreach ((string field, string[] keys) in CsvColumns)
        {
            int at = headings.FindIndex(h => keys.Contains(IeFileText.HeadingKey(h)));
            if (at >= 0)
                columns[field] = at;
        }

        var rpns = new List<IeRpn>();
        var none = new List<(string, string?)>();
        foreach (List<string> row in rows.Skip(columnsAt + 1).Where(r => !IsBlank(r)))
        {
            string Cell(string field) => columns.TryGetValue(field, out int at) && at < row.Count ? row[at].Trim() : string.Empty;
            decimal? Num(string field) => IeFileText.ParseNumber(Cell(field));

            if (Cell("rpn").Equals("NOT FOUND", StringComparison.OrdinalIgnoreCase))
            {
                none.Add((IeIds.Normalize(Cell("ppsn")), Blank(Cell("employment"))));
                continue;
            }

            rpns.Add(new IeRpn
            {
                RpnNumber = Cell("rpn"),
                Ppsn = IeIds.Normalize(Cell("ppsn")),
                EmploymentId = Blank(Cell("employment")),
                EmployerReference = Blank(Cell("reference")),
                FirstName = Cell("first"),
                FamilyName = Cell("family"),
                PreviousPpsn = Blank(IeIds.Normalize(Cell("previous"))),
                EffectiveDate = IeFileText.ParseDate(Cell("effective")) ?? default,
                EndDate = IeFileText.ParseDate(Cell("end")),
                IssueDate = IeFileText.ParseDate(Cell("issue")) ?? default,
                EmploymentCessationDate = IeFileText.ParseDate(Cell("cessation")),
                Basis = BasisOf(Cell("basis")),
                ExclusionOrder = IeFileText.ParseBool(Cell("exclusion")),
                StatePensionContributory = IeFileText.ParseBool(Cell("statePension")),
                YearlyTaxCredits = Num("credits") ?? 0m,
                TaxRates = CsvBands((Num("rate1"), Num("cut1")), (Num("rate2"), null)),
                PayForIncomeTaxToDate = Num("payTax") ?? 0m,
                IncomeTaxDeductedToDate = Num("taxDeducted") ?? 0m,
                UscStatus = UscOf(Cell("uscStatus")),
                UscRates = CsvBands((Num("usc1"), Num("uscCut1")), (Num("usc2"), Num("uscCut2")), (Num("usc3"), Num("uscCut3")), (Num("usc4"), Num("uscCut4"))),
                PayForUscToDate = Num("payUsc") ?? 0m,
                UscDeductedToDate = Num("uscDeducted") ?? 0m,
                LptToDeduct = Num("lpt") ?? 0m,
                PrsiExempt = IeFileText.ParseBool(Cell("prsiExempt")),
                PrsiClass = Blank(Cell("prsiClass")),
            });
        }

        int? year = int.TryParse(Head("taxyear"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : null;
        return new RpnFile(Head("employername"), IeIds.Normalize(Head("employerregistrationnumber")), year, rpns, none, []);
    }

    private static List<IeRateBand> CsvBands(params (decimal? Rate, decimal? CutOff)[] bands) =>
        [.. bands.Where(b => b.Rate != null).Select(b => new IeRateBand { Rate = b.Rate!.Value, YearlyCutOff = b.CutOff })];

    private static bool IsBlank(List<string> row) => row.All(c => c.Trim().Length == 0);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // An unknown basis is read as emergency, the basis that never takes too little tax.
    private static IeTaxBasis BasisOf(string? value) => IeFileText.HeadingKey(value ?? string.Empty) switch
    {
        "cumulative" => IeTaxBasis.Cumulative,
        "week1" => IeTaxBasis.Week1,
        _ => IeTaxBasis.Emergency,
    };

    private static IeUscStatus UscOf(string? value) => IeFileText.HeadingKey(value ?? string.Empty) switch
    {
        "exempt" => IeUscStatus.Exempt,
        "reduced" => IeUscStatus.Reduced,
        _ => IeUscStatus.Ordinary,
    };
}
