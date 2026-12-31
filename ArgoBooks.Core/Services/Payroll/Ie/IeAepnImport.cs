using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using AepnImportRecord = ArgoBooks.Core.Models.Payroll.Ie.IeAepnImport;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Why an AEPN import stopped before changing anything.</summary>
public enum IeAepnImportStopKind { Xml, Unreadable, NoEmployerNumber, OtherEmployer }

public sealed record IeAepnImportStop(IeAepnImportStopKind Kind, string Sentence, IReadOnlyList<object> Args);

public enum IeAepnImportNoteKind { NewEnrolment, NewRates, OptedOut, Suspended, NoLongerOnAepn, NotInCompany, OtherEmploymentId, Older, MissingBatches, NaersaError }

/// <summary>A line under the MyFutureFund table after an import: an English sentence, its arguments, and the employee it is about when there is one.</summary>
public sealed record IeAepnImportNote(IeAepnImportNoteKind Kind, string? EmployeeId, string Sentence, IReadOnlyList<object> Args);

/// <summary>One employee's AEPN entry as the import leaves it, with the full PPSN for the window to mask.</summary>
/// <param name="Entry">The entry now held; null when the employee is no longer on the AEPN.</param>
public sealed record IeAepnRow(string EmployeeId, string Name, string Ppsn, IeAepnEntry? Entry, IeAepnEntry? Previous);

/// <summary>An AEPN download read and matched to the company, before anything is changed.</summary>
public sealed record IeAepnImportResult(IReadOnlyList<string> FileNames, DateTime ImportedAt)
{
    public IeAepnImportStop? Stop { get; init; }

    public IReadOnlyList<IeAepnRow> Rows { get; init; } = [];

    public IReadOnlyList<IeAepnImportNote> Notes { get; init; } = [];

    /// <summary>The entries the files held.</summary>
    public int Entries { get; init; }

    public int Matched { get; init; }

    /// <summary>The entries no employee matched, or older than the one already held.</summary>
    public int Skipped { get; init; }

    /// <summary>The batches NAERSA split the AEPN into, and whether every one was read.</summary>
    public int MaxBatch { get; init; } = 1;

    public bool Complete { get; init; } = true;

    internal IReadOnlyList<(Employee Employee, IeAepnEntry? Entry)> Updates { get; init; } = [];
}

/// <summary>An applied AEPN import, which can be taken back and put back.</summary>
public sealed class IeAepnImportApplied
{
    private readonly CompanyData _data;
    private readonly bool _hadRecords;
    private readonly IReadOnlyList<(Employee Employee, IeAepnEntry? Before, IeAepnEntry? After)> _changes;

    internal IeAepnImportApplied(CompanyData data, AepnImportRecord record, IReadOnlyList<(Employee, IeAepnEntry?, IeAepnEntry?)> changes, bool hadRecords)
    {
        _data = data;
        Record = record;
        _changes = changes;
        _hadRecords = hadRecords;
    }

    public AepnImportRecord Record { get; }

    public void Undo()
    {
        foreach ((Employee employee, IeAepnEntry? before, _) in _changes)
            employee.Ie!.Aepn = before?.Copy();

        if (_data.IePayrollFilings is { } records)
        {
            records.AepnImports.Remove(Record);
            if (records.IsEmpty && !_hadRecords)
                _data.IePayrollFilings = null;
        }
    }

    public void Redo()
    {
        foreach ((Employee employee, _, IeAepnEntry? after) in _changes)
            employee.Ie!.Aepn = after?.Copy();

        IePayrollFilingRecords records = _data.IePayrollFilings ??= new IePayrollFilingRecords();
        if (!records.AepnImports.Contains(Record))
            records.AepnImports.Add(Record);
    }
}

/// <summary>Where an employee stands with MyFutureFund, as IE12's Status column shows it.</summary>
public enum IeEnrolmentStatus
{
    Enrolled,
    EnrolledFrom,
    EnrolledLeaving,
    EnrolledLeft,
    LeftEmployment,
    OptedOut,
    Suspended,
    Exempt,
    DeEnrolled,
    Retired,
    Died,
    OtherStatus,
    NotEnrolled,
    OccupationalPension,
    Prsa,
    Rac,
    Pepp,
    UnderAge,
    OverAge,
    RecentStart,
    EarnsUnder,
}

/// <summary>An employee's MyFutureFund status: NAERSA's when the AEPN has them, otherwise Argo Books' reading of their details.</summary>
public sealed record IeEnrolment(IeEnrolmentStatus Status, string Sentence, IReadOnlyList<object> Args, DateTime? Since, decimal EmployeeRate, decimal EmployerRate)
{
    /// <summary>Contributions are taken on pay from the enrolment date.</summary>
    public bool IsEnrolled => Status is IeEnrolmentStatus.Enrolled or IeEnrolmentStatus.EnrolledFrom or IeEnrolmentStatus.EnrolledLeaving
        or IeEnrolmentStatus.EnrolledLeft or IeEnrolmentStatus.LeftEmployment;
}

/// <summary>Reads the JSON AEPN downloaded from the MyFutureFund employer portal, batch after batch, and puts each entry on its employee (design 7.1).</summary>
public static class IeAepnImporter
{
    public const string XmlSentence = "Download the JSON version.";

    public const string UnreadableSentence = "Argo Books can't read this file. Choose the AEPN file the MyFutureFund portal downloaded, in JSON.";

    public const string NoEmployerNumberSentence = "Add your employer registration number in payroll setup before importing the AEPN.";

    public const string OtherEmployerSentence = "This AEPN is for employer registration number {0}, not {1}.";

    public const string NewEnrolmentSentence = "Tell {0} in writing that they were enrolled in MyFutureFund on {1}. The welcome letter is in the portal's secure mailbox.";

    public const string NewRatesSentence = "{0}'s MyFutureFund rates are now {1}% for them and {2}% for you.";

    public const string OptedOutSentence = "{0} opted out of MyFutureFund, so no contributions are taken.";

    public const string SuspendedSentence = "{0} suspended MyFutureFund contributions, so none are taken.";

    public const string NoLongerOnAepnSentence = "{0} isn't on the AEPN any more, so no contributions are taken.";

    public const string NotInCompanySentence = "The AEPN has {0}, who isn't an employee in Argo Books. It was skipped.";

    public const string OtherEmploymentIdSentence = "The AEPN has {0} under Employment ID {1}, but Argo Books has {2}. Check the Employment ID in the employee's details.";

    public const string OlderSentence = "The AEPN entry for {0} in this file is older than the one Argo Books has, so it was skipped.";

    public const string MissingBatchesSentence = "NAERSA split this AEPN into {0} files and Argo Books has read {1}. Import the rest too, so nobody is missed.";

    public const string NaersaErrorSentence = "NAERSA: {0}";

    public const string EnrolledSentence = "Enrolled";

    public const string EnrolledFromSentence = "Enrolled from {0}";

    public const string EnrolledLeavingSentence = "Enrolled, leaving {0}";

    public const string EnrolledLeftSentence = "Enrolled, left {0}";

    public const string LeftEmploymentSentence = "Left employment";

    public const string OptedOutStatus = "Opted out";

    public const string SuspendedStatus = "Contributions suspended";

    public const string ExemptStatus = "Exempt: earned over €{0} this year";

    public const string DeEnrolledStatus = "De-enrolled";

    public const string RetiredStatus = "Retired";

    public const string DiedStatus = "Died";

    public const string NotEnrolledSentence = "Not enrolled";

    public const string OccupationalPensionSentence = "Not enrolled: occupational pension through payroll";

    public const string PrsaSentence = "Not enrolled: PRSA through payroll";

    public const string RacSentence = "Not enrolled: RAC through payroll";

    public const string PeppSentence = "Not enrolled: PEPP through payroll";

    public const string UnderAgeSentence = "Not enrolled: under {0}";

    public const string OverAgeSentence = "Not enrolled: over {0}";

    public const string RecentStartSentence = "Not enrolled yet: started {0}";

    public const string EarnsUnderSentence = "Not enrolled: earns under €{0} a year";

    /// <summary>NAERSA can take up to 13 weeks after a start to enrol someone.</summary>
    public const int EnrolmentWeeks = 13;

    public static IeAepnImportResult Read(CompanyData data, string fileName, string text, DateTime importedAt) =>
        Read(data, [(fileName, text)], importedAt);

    /// <summary>Reads one or more AEPN files, one a batch, and works out what they change, without changing anything.</summary>
    public static IeAepnImportResult Read(CompanyData data, IReadOnlyList<(string FileName, string Text)> files, DateTime importedAt)
    {
        var result = new IeAepnImportResult([.. files.Select(f => f.FileName)], importedAt);
        if (files.Any(f => IeFileText.LooksLikeXml(f.Text)))
            return result with { Stop = new IeAepnImportStop(IeAepnImportStopKind.Xml, XmlSentence, []) };

        var batches = new List<AepnBatch>();
        foreach ((_, string text) in files)
        {
            if (Parse(text) is not { } batch)
                return result with { Stop = new IeAepnImportStop(IeAepnImportStopKind.Unreadable, UnreadableSentence, []) };
            batches.Add(batch);
        }
        if (batches.Count == 0)
            return result with { Stop = new IeAepnImportStop(IeAepnImportStopKind.Unreadable, UnreadableSentence, []) };

        string ours = IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber);
        if (ours.Length == 0)
            return result with { Stop = new IeAepnImportStop(IeAepnImportStopKind.NoEmployerNumber, NoEmployerNumberSentence, []) };
        if (batches.FirstOrDefault(b => b.EmployerNumber.Length > 0 && b.EmployerNumber != ours) is { } other)
            return result with { Stop = new IeAepnImportStop(IeAepnImportStopKind.OtherEmployer, OtherEmployerSentence, [other.EmployerNumber, ours]) };

        return Match(data, batches, result);
    }

    /// <summary>Puts the read entries on the employees and logs the import in the filing records.</summary>
    /// <exception cref="InvalidOperationException">The import stopped.</exception>
    public static IeAepnImportApplied Apply(CompanyData data, IeAepnImportResult result)
    {
        if (result.Stop != null)
            throw new InvalidOperationException("The AEPN import stopped: " + result.Stop.Kind);

        var changes = result.Updates.Select(u => (u.Employee, u.Employee.Ie!.Aepn?.Copy(), u.Entry?.Copy())).ToList();
        var record = new AepnImportRecord
        {
            ImportedAt = result.ImportedAt,
            FileName = string.Join(", ", result.FileNames),
            Entries = result.Entries,
            Matched = result.Matched,
            Skipped = result.Skipped,
        };

        var applied = new IeAepnImportApplied(data, record, changes, data.IePayrollFilings != null);
        applied.Redo();
        return applied;
    }

    /// <summary>The latest import, for IE12's "AEPN imported" line and Run payroll's warning when it is older than the pay date.</summary>
    public static AepnImportRecord? LastImport(CompanyData data) =>
        data.IePayrollFilings?.AepnImports.OrderBy(i => i.ImportedAt).LastOrDefault();

    /// <summary>The employee's MyFutureFund status on the day: NAERSA's when the AEPN has them, otherwise the first reason their details suggest.</summary>
    public static IeEnrolment Enrolment(Employee employee, DateTime today, IeMyFutureFundRates rates)
    {
        IeEmployee? ie = employee.Ie;
        if (ie?.Aepn is { } aepn)
            return FromAepn(aepn, ie.Leaving, today, rates);

        IeEnrolment Not(IeEnrolmentStatus status, string sentence, params object[] args) => new(status, sentence, args, null, 0m, 0m);

        IePension? pension = ie?.Pensions.FirstOrDefault(p => p.Type is IePensionType.Occupational or IePensionType.Prsa or IePensionType.Rac or IePensionType.Pepp
            && (p.From is not { } from || from.Date <= today.Date) && (p.To is not { } to || to.Date >= today.Date));
        if (pension != null)
        {
            return pension.Type switch
            {
                IePensionType.Prsa => Not(IeEnrolmentStatus.Prsa, PrsaSentence),
                IePensionType.Rac => Not(IeEnrolmentStatus.Rac, RacSentence),
                IePensionType.Pepp => Not(IeEnrolmentStatus.Pepp, PeppSentence),
                _ => Not(IeEnrolmentStatus.OccupationalPension, OccupationalPensionSentence),
            };
        }

        if (ie?.DateOfBirth is { } born)
        {
            int age = IeMinimumWage.Age(born, today);
            if (age < rates.MinimumAge)
                return Not(IeEnrolmentStatus.UnderAge, UnderAgeSentence, rates.MinimumAge);
            if (age > rates.MaximumAge)
                return Not(IeEnrolmentStatus.OverAge, OverAgeSentence, rates.MaximumAge);
        }

        if (employee.StartDate is { } start && start.Date <= today.Date && today.Date < start.Date.AddDays(EnrolmentWeeks * 7))
            return Not(IeEnrolmentStatus.RecentStart, RecentStartSentence, start.Date);

        if (YearlyPay(employee, today) is { } yearly && yearly < rates.EligibleEarnings)
            return Not(IeEnrolmentStatus.EarnsUnder, EarnsUnderSentence, rates.EligibleEarnings);

        return Not(IeEnrolmentStatus.NotEnrolled, NotEnrolledSentence);
    }

    private static IeEnrolment FromAepn(IeAepnEntry aepn, IeLeaving? leaving, DateTime today, IeMyFutureFundRates rates)
    {
        IeEnrolment Is(IeEnrolmentStatus status, string sentence, params object[] args) =>
            new(status, sentence, args, aepn.EnrolmentDate?.Date, aepn.EmployeeRate, aepn.EmployerRate);

        switch (IeFileText.HeadingKey(aepn.Status))
        {
            case "active":
                if (aepn.EnrolmentDate is { } from && from.Date > today.Date)
                    return Is(IeEnrolmentStatus.EnrolledFrom, EnrolledFromSentence, from.Date);
                if (leaving is { } left)
                {
                    return left.LastDay.Date < today.Date
                        ? Is(IeEnrolmentStatus.EnrolledLeft, EnrolledLeftSentence, left.LastDay.Date)
                        : Is(IeEnrolmentStatus.EnrolledLeaving, EnrolledLeavingSentence, left.LastDay.Date);
                }
                return Is(IeEnrolmentStatus.Enrolled, EnrolledSentence);
            case "leftemploymentextended":
                return Is(IeEnrolmentStatus.LeftEmployment, LeftEmploymentSentence);
            case "optedout":
                return Is(IeEnrolmentStatus.OptedOut, OptedOutStatus);
            case "suspended":
                return Is(IeEnrolmentStatus.Suspended, SuspendedStatus);
            case "exempt":
                return Is(IeEnrolmentStatus.Exempt, ExemptStatus, rates.EarningsCap);
            case "deenrolled":
                return Is(IeEnrolmentStatus.DeEnrolled, DeEnrolledStatus);
            case "retired":
                return Is(IeEnrolmentStatus.Retired, RetiredStatus);
            case "death":
                return Is(IeEnrolmentStatus.Died, DiedStatus);
            default:
                return Is(IeEnrolmentStatus.OtherStatus, "{0}", aepn.Status);
        }
    }

    // A salary is yearly; an hourly rate needs contracted hours to say what a year comes to.
    private static decimal? YearlyPay(Employee employee, DateTime today)
    {
        decimal rate = IePay.RateOn(employee, today);
        if (rate <= 0m)
            return null;
        if (employee.PayType == PayType.Salary)
            return rate;
        return employee.Ie?.ContractedHoursPerWeek is { } hours and > 0m ? rate * hours * 52m : null;
    }

    private static IeAepnImportResult Match(CompanyData data, List<AepnBatch> batches, IeAepnImportResult result)
    {
        List<Employee> irish = [.. data.Employees.Where(e => e.Ie != null)];
        var updates = new Dictionary<Employee, IeAepnEntry?>(ReferenceEqualityComparer.Instance);
        var onAepn = new HashSet<Employee>(ReferenceEqualityComparer.Instance);
        var notes = new List<IeAepnImportNote>();
        int skipped = 0;
        int entries = 0;

        foreach (AepnRead read in batches.SelectMany(b => b.Rows).OrderBy(r => r.Entry.DownloadedAt ?? DateTime.MinValue))
        {
            entries++;
            IeAepnEntry entry = read.Entry;
            List<Employee> same = [.. irish.Where(e => IeIds.Normalize(e.Ie!.Ppsn) == entry.Ppsn).OrderBy(e => e.IsArchived)];
            Employee? employee = same.FirstOrDefault(e => string.Equals(e.Ie!.EmploymentId.Trim(), entry.EmploymentId, StringComparison.Ordinal));
            if (employee == null && same.Count == 1)
            {
                employee = same[0];
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.OtherEmploymentId, employee.Id, OtherEmploymentIdSentence,
                    [IeRpnFiles.NameOf(employee), entry.EmploymentId, employee.Ie!.EmploymentId]));
            }
            if (employee == null)
            {
                skipped++;
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.NotInCompany, null, NotInCompanySentence, [$"{read.FirstName} {read.FamilyName}".Trim()]));
                continue;
            }

            onAepn.Add(employee);
            IeAepnEntry? held = updates.TryGetValue(employee, out IeAepnEntry? earlier) ? earlier : employee.Ie!.Aepn;
            if (held?.DownloadedAt is { } heldAt && entry.DownloadedAt is { } at && at < heldAt)
            {
                skipped++;
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.Older, employee.Id, OlderSentence, [IeRpnFiles.NameOf(employee)]));
                continue;
            }

            IeAepnEntry stored = entry.Copy();
            if (held != null && held.EmploymentId == stored.EmploymentId)
                stored.ExitDate = held.ExitDate;
            updates[employee] = stored;
        }

        int maxBatch = batches.Max(b => b.MaxBatch);
        HashSet<int> batchesRead = [.. batches.Select(b => b.Batch)];
        bool complete = Enumerable.Range(1, maxBatch).All(batchesRead.Contains);
        if (!complete)
            notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.MissingBatches, null, MissingBatchesSentence, [maxBatch, batchesRead.Count(b => b <= maxBatch)]));

        // Only the whole AEPN shows who has left it; one batch alone says nothing about the people in the others.
        if (complete)
        {
            foreach (Employee employee in irish.Where(e => e.Ie!.Aepn != null && !onAepn.Contains(e) && !e.IsArchived))
            {
                updates[employee] = null;
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.NoLongerOnAepn, employee.Id, NoLongerOnAepnSentence, [IeRpnFiles.NameOf(employee)]));
            }
        }

        foreach ((Employee employee, IeAepnEntry? entry) in updates)
        {
            if (entry == null)
                continue;
            string name = IeRpnFiles.NameOf(employee);
            IeAepnEntry? before = employee.Ie!.Aepn;
            bool active = IeFileText.HeadingKey(entry.Status) == "active" && (entry.EmployeeRate > 0m || entry.EmployerRate > 0m);
            bool wasActive = before != null && IeFileText.HeadingKey(before.Status) == "active";
            if (active && (!wasActive || before!.EnrolmentDate != entry.EnrolmentDate))
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.NewEnrolment, employee.Id, NewEnrolmentSentence, [name, entry.EnrolmentDate?.Date ?? result.ImportedAt.Date]));
            else if (active && (before!.EmployeeRate != entry.EmployeeRate || before.EmployerRate != entry.EmployerRate))
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.NewRates, employee.Id, NewRatesSentence, [name, entry.EmployeeRate, entry.EmployerRate]));
            else if (before?.Status != entry.Status && IeFileText.HeadingKey(entry.Status) == "optedout")
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.OptedOut, employee.Id, OptedOutSentence, [name]));
            else if (before?.Status != entry.Status && IeFileText.HeadingKey(entry.Status) == "suspended")
                notes.Add(new IeAepnImportNote(IeAepnImportNoteKind.Suspended, employee.Id, SuspendedSentence, [name]));
        }

        notes.AddRange(batches.SelectMany(b => b.Errors).Distinct().Select(e => new IeAepnImportNote(IeAepnImportNoteKind.NaersaError, null, NaersaErrorSentence, [e])));

        List<Employee> changed = [.. irish.Where(updates.ContainsKey)];
        return result with
        {
            Rows = [.. changed.Select(e => new IeAepnRow(e.Id, IeRpnFiles.NameOf(e), IeIds.Normalize(e.Ie!.Ppsn), updates[e], e.Ie.Aepn))],
            Notes = notes,
            Entries = entries,
            Matched = updates.Values.Count(v => v != null),
            Skipped = skipped,
            MaxBatch = maxBatch,
            Complete = complete,
            Updates = [.. changed.Select(e => (e, updates[e]))],
        };
    }

    private sealed record AepnRead(IeAepnEntry Entry, string FirstName, string FamilyName);

    private sealed record AepnBatch(string EmployerNumber, int Batch, int MaxBatch, List<AepnRead> Rows, List<string> Errors);

    private static AepnBatch? Parse(string text)
    {
        if (!IeFileText.LooksLikeJson(text))
            return null;
        try
        {
            using JsonDocument document = JsonDocument.Parse(text.TrimStart('\uFEFF'), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            JsonElement root = document.RootElement;
            JsonElement data = IeFileText.Property(root, "data") ?? root;
            JsonElement body = IeFileText.Property(data, "aepnResponseBody") ?? data;
            if (IeFileText.Property(body, "aepnDataset") == null && IeFileText.Property(data, "totalCount") == null)
                return null;

            JsonElement inputs = IeFileText.Property(root, "inputFields") ?? default;
            string employer = IeIds.Normalize(IeFileText.Text(inputs, "employerReg") ?? IeFileText.Text(data, "employerReg"));
            int batch = (int)(IeFileText.Number(data, "batchNumber") ?? 1m);
            int maxBatch = (int)(IeFileText.Number(data, "maxBatchNumber") ?? batch);
            List<AepnRead> rows = [.. IeFileText.Array(body, "aepnDataset").Select(EntryOf).Where(r => r.Entry.Ppsn.Length > 0)];

            List<string> errors = [];
            if (IeFileText.Property(root, "errors") is { } block)
            {
                errors.AddRange(IeFileText.Array(block, "errorDetails")
                    .Select(e => string.Join(" ", new[] { IeFileText.Text(e, "errorCode"), IeFileText.Text(e, "message") }.Where(s => !string.IsNullOrWhiteSpace(s))))
                    .Where(s => s.Length > 0));
            }

            return new AepnBatch(employer, Math.Max(batch, 1), Math.Max(Math.Max(maxBatch, batch), 1), rows, errors);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or OverflowException)
        {
            return null;
        }
    }

    private static AepnRead EntryOf(JsonElement e) => new(new IeAepnEntry
    {
        AepnNumber = IeFileText.Text(e, "aepnNumber")?.Trim() ?? string.Empty,
        Ppsn = IeIds.Normalize(IeFileText.Text(e, "employeePPSN")),
        EmploymentId = IeFileText.Text(e, "employmentID")?.Trim() ?? string.Empty,
        EnrolmentDate = IeFileText.ParseDate(IeFileText.Text(e, "aepnEnrolmentDate")),
        Status = IeFileText.Text(e, "enrolmentStatus")?.Trim() ?? string.Empty,
        ChangeEvent = IeFileText.Text(e, "aepnChangeEvent") is { Length: > 0 } change ? change.Trim() : null,
        IssueDate = IeFileText.ParseDate(IeFileText.Text(e, "aepnIssueDate")),
        EmployeeRate = IeFileText.Number(e, "eeContributionRate") ?? 0m,
        EmployerRate = IeFileText.Number(e, "erContributionRate") ?? 0m,
        DownloadedAt = IeFileText.ParseDateTime(IeFileText.Text(e, "aepnDownloadDateTime")),
    }, IeFileText.Text(e, "employeeFirstName")?.Trim() ?? string.Empty, IeFileText.Text(e, "employeeFamilyName")?.Trim() ?? string.Empty);
}
