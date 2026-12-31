using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

public enum IeSubmissionProblemKind
{
    NoEmployerNumber,
    EmployerNumber,
    AgentTain,
    RunReference,
    Empty,
    PayDate,
    Ppsn,
    EmploymentId,
    EmployerReference,
    DateOfBirth,
    Address,
    Eircode,
    CountryCode,
    Name,
    NameCharacters,
    LineItemId,
    LeaveBeforeStart,
    PrsiWeeks,
    TracingNumber,
    GrossBelowPayForIncomeTax,
    GrossBelowPayForUsc,
    UscPayBelowTaxPay,
    EmergencyWithNoTax,
    UscOnExemptEmployee,
    RepeatedLine,
    Duplicate,
    LineItemIdTwice,
}

/// <summary>Something that stops a payroll submission file being written, with the employee it is about when there is one.</summary>
public sealed record IeSubmissionProblem(IeSubmissionProblemKind Kind, string? EmployeeId, IReadOnlyList<object> Args);

/// <summary>A PRSI class and subclass, such as A1, and the insurable weeks the payslip reports at it.</summary>
public sealed record IePrsiClassWeeks(string PrsiClass, int Weeks);

/// <summary>One payslip as the payroll submission carries it, with the full PPSN.</summary>
public sealed record IePayslip(string EmployeeId, string Name)
{
    public string LineItemId { get; init; } = string.Empty;

    /// <summary>The line item this payslip amends, sent as previousLineItemID.</summary>
    public string? PreviousLineItemId { get; init; }

    /// <summary>The PPSN, Employment ID, employer reference, name, start and leave dates and director marker the payslip carries.</summary>
    public IeReportedDetails Details { get; init; } = new();

    /// <summary>The address lines, sent only without a PPSN.</summary>
    public IReadOnlyList<string> AddressLines { get; init; } = [];

    public string County { get; init; } = string.Empty;

    public string Eircode { get; init; } = string.Empty;

    public string CountryCode { get; init; } = string.Empty;

    /// <summary>The date of birth, sent only without a PPSN.</summary>
    public DateTime? DateOfBirth { get; init; }

    public PayFrequency Frequency { get; init; }

    public int PayPeriod { get; init; }

    /// <summary>The periods in the year for weekly, fortnightly and four-weekly pay; null for monthly, which Revenue's rule 2025 leaves unset.</summary>
    public int? NumberOfPayPeriods { get; init; }

    /// <summary>The RPN the pay was worked out with; null under emergency tax without one.</summary>
    public string? RpnNumber { get; init; }

    /// <summary>The credits used, sent without an RPN.</summary>
    public decimal TaxCredits { get; init; }

    /// <summary>The standard rate cut-off used, sent without an RPN.</summary>
    public decimal StandardRateCutOff { get; init; }

    public IeTaxBasis Basis { get; init; }

    public bool ExclusionOrder { get; init; }

    public DateTime PayDate { get; init; }

    public decimal GrossPay { get; init; }

    public decimal PayForIncomeTax { get; init; }

    public decimal IncomeTax { get; init; }

    public decimal PayForPrsi { get; init; }

    public bool PrsiExempt { get; init; }

    public IePrsiExemptReason? PrsiExemptReason { get; init; }

    /// <summary>This period's insurable weeks per subclass; empty only for the exemptions that need none.</summary>
    public IReadOnlyList<IePrsiClassWeeks> PrsiClasses { get; init; } = [];

    public decimal EmployeePrsi { get; init; }

    public decimal EmployerPrsi { get; init; }

    public decimal PayForUsc { get; init; }

    public IeUscStatus UscStatus { get; init; }

    public decimal Usc { get; init; }

    public decimal Lpt { get; init; }

    public decimal GrossMedicalInsurance { get; init; }

    public decimal TaxableBenefits { get; init; }

    public decimal EmployeeRbs { get; init; }

    public decimal EmployerRbs { get; init; }

    public decimal EmployeePrsa { get; init; }

    public decimal EmployerPrsa { get; init; }

    public decimal EmployeeRac { get; init; }

    public decimal EmployeeAvc { get; init; }

    public decimal EmployeePepp { get; init; }

    public decimal EmployerPepp { get; init; }

    /// <summary>The tracing numbers of pensions the employee joined with this pay.</summary>
    public IReadOnlyList<string> TracingNumbers { get; init; } = [];

    /// <summary>The line item Revenue holds that this payslip replaces, by amending or deleting it; the line keeps it as its previous line item id.</summary>
    internal string? Replaces { get; init; }

    /// <summary>The employment's start date, which a leave date is checked against.</summary>
    internal DateTime? EmploymentStart { get; init; }

    /// <summary>PRSI weeks a correction puts right, which the line takes when the file is recorded.</summary>
    internal IReadOnlyList<IePrsiClassWeeks>? CorrectedWeeks { get; init; }

    internal PayRunLine Line { get; init; } = null!;
}

/// <summary>One payroll submission for a pay run: the original, a correction in the same run reference, or one that deletes a voided run's payslips.</summary>
public sealed record IePayrollSubmission(
    string RunId,
    int TaxYear,
    string EmployerRegistrationNumber,
    string PayrollRunReference,
    int Count,
    IeSubmissionKind Kind,
    DateTime PayDate,
    PayFrequency Frequency,
    DateTime MadeAt)
{
    public string SubmissionId => $"{PayrollRunReference}-{Count.ToString(CultureInfo.InvariantCulture)}";

    public string SoftwareVersion { get; init; } = string.Empty;

    public string? AgentTain { get; init; }

    public IReadOnlyList<IePayslip> Payslips { get; init; } = [];

    public IReadOnlyList<string> LineItemIdsToDelete { get; init; } = [];

    /// <summary>Employees whose PPSN, Employment ID or name the file changes, for the MyFutureFund file's changed list.</summary>
    public IReadOnlyList<string> IdentityChanged { get; init; } = [];

    /// <summary>Such as Payroll-1234567FA-WEEKLY-2027-W05-1.json.</summary>
    public string FileName => $"Payroll-{EmployerRegistrationNumber}-{SubmissionId}.json";

    public decimal TotalTax => Payslips.Sum(p => p.IncomeTax);

    public decimal TotalUsc => Payslips.Sum(p => p.Usc);

    public decimal TotalPrsi => Payslips.Sum(p => p.EmployeePrsi + p.EmployerPrsi);

    public decimal TotalLpt => Payslips.Sum(p => p.Lpt);
}

/// <summary>A change to the Revenue filing records and the pay lines it stamps, which can be taken back and put back.</summary>
public sealed class IeFilingChange
{
    private readonly CompanyData _data;
    private readonly bool _hadRecords;
    private readonly Snapshot _before;
    private readonly Snapshot _after;
    private readonly IReadOnlyList<(IePayLine Line, LineState Before, LineState After)> _lines;

    private IeFilingChange(CompanyData data, bool hadRecords, Snapshot before, Snapshot after, IReadOnlyList<(IePayLine, LineState, LineState)> lines)
    {
        _data = data;
        _hadRecords = hadRecords;
        _before = before;
        _after = after;
        _lines = lines;
    }

    /// <summary>The payroll submission the change recorded or updated, when it is about one.</summary>
    public IeSubmission? Submission { get; private init; }

    /// <summary>The Enhanced Reporting file the change recorded or updated, when it is about one.</summary>
    public IeErrFile? ErrFile { get; private init; }

    public void Undo()
    {
        foreach ((IePayLine line, LineState before, _) in _lines)
            before.Set(line);
        if (_data.IePayrollFilings is not { } records)
            return;
        _before.Set(records);
        if (records.IsEmpty && !_hadRecords)
            _data.IePayrollFilings = null;
    }

    public void Redo()
    {
        foreach ((IePayLine line, _, LineState after) in _lines)
            after.Set(line);
        _after.Set(_data.IePayrollFilings ??= new IePayrollFilingRecords());
    }

    internal static IeFilingChange Make(CompanyData data, IEnumerable<IePayLine> lines, Action<IePayrollFilingRecords> change,
        Func<IePayrollFilingRecords, IeSubmission?>? submission = null, Func<IePayrollFilingRecords, IeErrFile?>? errFile = null)
    {
        bool hadRecords = data.IePayrollFilings != null;
        IePayrollFilingRecords records = data.IePayrollFilings ??= new IePayrollFilingRecords();
        List<IePayLine> touched = [.. lines.Distinct()];
        List<LineState> linesBefore = [.. touched.Select(LineState.Of)];
        Snapshot before = Snapshot.Of(records);

        change(records);

        return new IeFilingChange(data, hadRecords, before, Snapshot.Of(records), [.. touched.Select((l, i) => (l, linesBefore[i], LineState.Of(l)))])
        {
            Submission = submission?.Invoke(records),
            ErrFile = errFile?.Invoke(records),
        };
    }

    private sealed record Snapshot(List<IeSubmission> Submissions, List<IeErrFile> ErrFiles, List<IeStatementAccepted> Statements)
    {
        public static Snapshot Of(IePayrollFilingRecords records) =>
            new([.. records.Submissions.Select(s => s.Copy())], [.. records.ErrFiles.Select(f => f with { })], [.. records.StatementsAccepted.Select(s => s with { })]);

        public void Set(IePayrollFilingRecords records)
        {
            records.Submissions = [.. Submissions.Select(s => s.Copy())];
            records.ErrFiles = [.. ErrFiles.Select(f => f with { })];
            records.StatementsAccepted = [.. Statements.Select(s => s with { })];
        }
    }

    private sealed record LineState(string? LineItemId, int SubmissionCount, string? PreviousLineItemId, IeReportedDetails? Reported, List<IePrsiWeekLine> Weeks)
    {
        public static LineState Of(IePayLine line) =>
            new(line.LineItemId, line.SubmissionCount, line.PreviousLineItemId, line.Reported, [.. line.Prsi.Weeks.Select(Copy)]);

        public void Set(IePayLine line)
        {
            line.LineItemId = LineItemId;
            line.SubmissionCount = SubmissionCount;
            line.PreviousLineItemId = PreviousLineItemId;
            line.Reported = Reported;
            line.Prsi.Weeks = [.. Weeks.Select(Copy)];
        }

        private static IePrsiWeekLine Copy(IePrsiWeekLine w) =>
            new() { Subclass = w.Subclass, Weeks = w.Weeks, Pay = w.Pay, Employee = w.Employee, Employer = w.Employer, Credit = w.Credit };
    }
}

/// <summary>Revenue's payroll submission for an approved pay run, in ROS's JSON envelope for "Upload payroll file" (design 6.1).</summary>
public static partial class IePayrollSubmissionFile
{
    public const string RequestType = "payrollSubmission";

    /// <summary>The most insurable weeks Revenue takes on one payslip (rule 2036).</summary>
    public const int MaxInsurableWeeks = 56;

    public const string RunReferenceSentence = "The pay run reference {0} doesn't fit Revenue's file, which takes up to 50 letters, digits, underscores and hyphens.";

    public const string EmptySentence = "The file has no payslips and nothing to delete.";

    /// <summary>{0} the pay date, {1} the tax year.</summary>
    public const string PayDateSentence = "The pay date {0} isn't in {1}, the tax year Revenue files this pay run under.";

    public const string EmployerReferenceSentence = "{0} has no PPSN, so Revenue's file needs an employer reference of up to 50 characters. Add one in the employee's details.";

    public const string DateOfBirthSentence = "{0} has no PPSN, so Revenue's file needs their date of birth. Add it in the employee's details.";

    public const string AddressSentence = "{0} has no PPSN, so Revenue's file needs the first line of their address. Add it in the employee's details.";

    /// <summary>{1} the Eircode.</summary>
    public const string EircodeSentence = "{0}'s Eircode {1} isn't 7 or 8 letters and digits. Check it in the employee's details.";

    /// <summary>{1} the country code.</summary>
    public const string CountryCodeSentence = "{0}'s country code {1} isn't three letters, such as IRL. Check it in the employee's details.";

    /// <summary>{1} the line item id.</summary>
    public const string LineItemIdSentence = "{0}'s line item id {1} doesn't fit Revenue's file, which takes up to 50 letters, digits, underscores and hyphens. Check their Employment ID or employer reference.";

    /// <summary>{1} the leave date, {2} the start date.</summary>
    public const string LeaveBeforeStartSentence = "{0}'s leave date {1} is before their start date {2}, which Revenue refuses.";

    /// <summary>{1} the weeks, {2} the most Revenue takes.</summary>
    public const string PrsiWeeksSentence = "{0}'s payslip reports {1} PRSI weeks, more than the {2} Revenue takes.";

    /// <summary>{1} the tracing number.</summary>
    public const string TracingNumberSentence = "{0}'s pension tracing number {1} isn't PB and up to 6 digits. Check it in the employee's pension details.";

    public const string RepeatedLineSentence = "{0} is in this pay run more than once, which Revenue refuses.";

    /// <summary>{0} the line item ids.</summary>
    public const string LineItemIdTwiceSentence = "The line item id {0} is in the file more than once, which Revenue refuses.";

    [GeneratedRegex(@"^PB[0-9]{1,6}$")]
    private static partial Regex TracingPattern();

    [GeneratedRegex(@"^[A-Za-z0-9 ]{7,8}$")]
    private static partial Regex EircodePattern();

    [GeneratedRegex(@"^[A-Za-z]{3}$")]
    private static partial Regex CountryPattern();

    /// <summary>The run's original submission, built afresh from the employees' details until it is sent; null for a draft, a voided run or a reversal, a run with no Irish lines, or once it has been sent (corrections come from <see cref="IeCorrections"/>).</summary>
    /// <param name="madeAt">When the file is made, in Irish time.</param>
    public static IePayrollSubmission? For(CompanyData data, PayRun run, DateTime madeAt, string softwareVersion)
    {
        if (!IePayrollService.Stands(run))
            return null;
        List<PayRunLine> lines = [.. run.Lines.Where(l => l.Ie != null)];
        if (lines.Count == 0 || Original(data, run.Id) is { Status: not IeSubmissionStatus.FileReady })
            return null;

        IePayrollSubmission submission = Empty(data, run, ReferenceOf(lines[0].Ie!), 1, IeSubmissionKind.Original, madeAt, softwareVersion);
        var payslips = new List<IePayslip>();
        foreach (PayRunLine line in lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            IeReportedDetails details = Fresh(data, run, line, employee);
            payslips.Add(Payslip(data, run, line, employee, details, LineItemIdFor(submission.PayrollRunReference, details, 1)));
        }

        return submission with { Payslips = payslips };
    }

    /// <summary>The run's first submission in the filing records, whatever its status.</summary>
    public static IeSubmission? Original(CompanyData data, string runId) =>
        data.IePayrollFilings?.Submissions.FirstOrDefault(s => s.RunId == runId && s.Kind == IeSubmissionKind.Original);

    /// <summary>The run's submissions in the order they were made.</summary>
    public static IReadOnlyList<IeSubmission> SubmissionsFor(CompanyData data, string runId) =>
        [.. (data.IePayrollFilings?.Submissions ?? []).Where(s => s.RunId == runId).OrderBy(s => s.MadeAt)];

    /// <summary>What stops the file being written; empty when it can be.</summary>
    public static IReadOnlyList<IeSubmissionProblem> Problems(IePayrollSubmission submission)
    {
        var problems = new List<IeSubmissionProblem>();
        if (submission.EmployerRegistrationNumber.Length == 0)
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.NoEmployerNumber, null, []));
        else if (!IeIds.IsEmployerNumber(submission.EmployerRegistrationNumber))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.EmployerNumber, null, [submission.EmployerRegistrationNumber]));
        if (submission.AgentTain != null && !IeFileText.IsTain(submission.AgentTain))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.AgentTain, null, [submission.AgentTain]));
        if (!IeFileText.IsReference(submission.SubmissionId, 50))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.RunReference, null, [submission.PayrollRunReference]));
        if (submission.Payslips.Count == 0 && submission.LineItemIdsToDelete.Count == 0)
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.Empty, null, []));
        if (submission.Payslips.Count > 0 && submission.PayDate.Year != submission.TaxYear)
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.PayDate, null, [submission.PayDate.Date, submission.TaxYear]));

        foreach (IePayslip payslip in submission.Payslips)
            problems.AddRange(PayslipProblems(payslip));

        foreach (IGrouping<string, IePayslip> twice in submission.Payslips.GroupBy(p => p.EmployeeId).Where(g => g.Count() > 1))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.RepeatedLine, twice.Key, [twice.First().Name]));
        foreach (IGrouping<(string, string), IePayslip> same in submission.Payslips
                     .Where(p => p.Details.Ppsn.Length > 0)
                     .GroupBy(p => (p.Details.Ppsn, p.Details.EmploymentId))
                     .Where(g => g.Select(p => p.EmployeeId).Distinct().Count() > 1))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.Duplicate, same.First().EmployeeId, [string.Join(", ", same.Select(p => p.Name).Distinct())]));
        foreach (IGrouping<string, IePayslip> ids in submission.Payslips.GroupBy(p => p.LineItemId).Where(g => g.Select(p => p.EmployeeId).Distinct().Count() > 1))
            problems.Add(new IeSubmissionProblem(IeSubmissionProblemKind.LineItemIdTwice, null, [ids.Key]));

        return problems;
    }

    /// <summary>The English sentence for a problem, with {0} and on for its arguments.</summary>
    public static string Sentence(IeSubmissionProblem problem) => problem.Kind switch
    {
        IeSubmissionProblemKind.NoEmployerNumber => IeRpnFiles.NoEmployerNumberSentence,
        IeSubmissionProblemKind.EmployerNumber => IeRpnFiles.EmployerNumberSentence,
        IeSubmissionProblemKind.AgentTain => IeRpnFiles.AgentTainSentence,
        IeSubmissionProblemKind.RunReference => RunReferenceSentence,
        IeSubmissionProblemKind.Empty => EmptySentence,
        IeSubmissionProblemKind.PayDate => PayDateSentence,
        IeSubmissionProblemKind.Ppsn => IeRpnFiles.PpsnSentence,
        IeSubmissionProblemKind.EmploymentId => IeRpnFiles.EmploymentIdSentence,
        IeSubmissionProblemKind.EmployerReference => EmployerReferenceSentence,
        IeSubmissionProblemKind.DateOfBirth => DateOfBirthSentence,
        IeSubmissionProblemKind.Address => AddressSentence,
        IeSubmissionProblemKind.Eircode => EircodeSentence,
        IeSubmissionProblemKind.CountryCode => CountryCodeSentence,
        IeSubmissionProblemKind.Name => IeRpnFiles.NameSentence,
        IeSubmissionProblemKind.NameCharacters => IeRpnFiles.NameCharactersSentence,
        IeSubmissionProblemKind.LineItemId => LineItemIdSentence,
        IeSubmissionProblemKind.LeaveBeforeStart => LeaveBeforeStartSentence,
        IeSubmissionProblemKind.PrsiWeeks => PrsiWeeksSentence,
        IeSubmissionProblemKind.TracingNumber => TracingNumberSentence,
        IeSubmissionProblemKind.GrossBelowPayForIncomeTax => IeEngineNotes.GrossBelowPayForIncomeTaxSentence,
        IeSubmissionProblemKind.GrossBelowPayForUsc => IeEngineNotes.GrossBelowPayForUscSentence,
        IeSubmissionProblemKind.UscPayBelowTaxPay => IeEngineNotes.UscPayBelowTaxPaySentence,
        IeSubmissionProblemKind.EmergencyWithNoTax => IeEngineNotes.EmergencyWithNoTaxSentence,
        IeSubmissionProblemKind.UscOnExemptEmployee => IeEngineNotes.UscOnExemptEmployeeSentence,
        IeSubmissionProblemKind.RepeatedLine => RepeatedLineSentence,
        IeSubmissionProblemKind.Duplicate => IeRpnFiles.DuplicateSentence,
        IeSubmissionProblemKind.LineItemIdTwice => LineItemIdTwiceSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    /// <summary>The file's JSON: ROS's envelope with the REST PayrollSubmission as its request body.</summary>
    /// <exception cref="ArgumentException">The submission has problems.</exception>
    public static string Write(IePayrollSubmission submission)
    {
        if (Problems(submission).FirstOrDefault() is { } problem)
            throw new ArgumentException("The payroll submission file can't be written: " + problem.Kind, nameof(submission));

        var body = new JsonObject();
        if (submission.Payslips.Count > 0 || submission.LineItemIdsToDelete.Count == 0)
            body["payslips"] = new JsonArray([.. submission.Payslips.Select(PayslipJson)]);
        if (submission.LineItemIdsToDelete.Count > 0)
            body["lineItemIDsToDelete"] = new JsonArray([.. submission.LineItemIdsToDelete.Select(id => (JsonNode)new JsonObject { ["lineItem"] = id })]);

        var root = new JsonObject
        {
            ["requestType"] = RequestType,
            ["employerRegistrationNumber"] = submission.EmployerRegistrationNumber,
            ["taxYear"] = submission.TaxYear,
            ["softwareUsed"] = IeFileText.SoftwareUsed,
            ["softwareVersion"] = submission.SoftwareVersion,
        };
        if (submission.AgentTain != null)
            root["agentTain"] = submission.AgentTain;
        root["payrollRunReference"] = submission.PayrollRunReference;
        root["submissionID"] = submission.SubmissionId;
        root["requestBody"] = body;
        return IeFileText.Write(root);
    }

    /// <summary>The file as UTF-8 without a byte order mark, as ROS reads it.</summary>
    public static byte[] Bytes(IePayrollSubmission submission) => IeFileText.Bytes(Write(submission));

    /// <summary>Logs the file in the filing records as File ready, replacing an earlier file of the same kind for the run not yet sent, and stores its line item ids and reported details on the lines.</summary>
    public static IeFilingChange Record(CompanyData data, IePayrollSubmission submission)
    {
        List<IePayLine> lines = [.. submission.Payslips.Select(p => p.Line.Ie!)];
        return IeFilingChange.Make(data, lines, records =>
        {
            records.Submissions.RemoveAll(s => s.RunId == submission.RunId && s.Kind == submission.Kind && s.Status == IeSubmissionStatus.FileReady);
            records.Submissions.Add(new IeSubmission
            {
                RunId = submission.RunId,
                RunReference = submission.PayrollRunReference,
                SubmissionId = submission.SubmissionId,
                Kind = submission.Kind,
                MadeAt = submission.MadeAt,
                FileName = submission.FileName,
                Status = IeSubmissionStatus.FileReady,
                LineItemIds = [.. submission.Payslips.Select(p => p.LineItemId)],
                LineItemIdsToDelete = [.. submission.LineItemIdsToDelete],
            });
            foreach (IePayslip payslip in submission.Payslips)
                Stamp(payslip, submission.Count);
        }, records => records.Submissions.Last(s => s.RunId == submission.RunId && s.SubmissionId == submission.SubmissionId));
    }

    /// <summary>Revenue's name for the pay frequency.</summary>
    public static string FrequencyName(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => "WEEKLY",
        PayFrequency.Biweekly => "FORTNIGHTLY",
        PayFrequency.FourWeekly => "FOUR_WEEKLY",
        PayFrequency.Monthly => "MONTHLY",
        _ => "OTHER",
    };

    internal static IePayrollSubmission Empty(CompanyData data, PayRun run, string reference, int count, IeSubmissionKind kind, DateTime madeAt, string softwareVersion)
    {
        IePayrollSetup? setup = data.Settings.Company.IePayroll;
        IePayLine? first = run.Lines.Select(l => l.Ie).FirstOrDefault(ie => ie != null);
        return new IePayrollSubmission(run.Id, first?.TaxYear ?? run.PayDate.Year, IeIds.Normalize(setup?.EmployerRegistrationNumber), reference, count, kind,
            run.PayDate.Date, first?.Frequency ?? PayFrequency.Weekly, madeAt)
        {
            SoftwareVersion = softwareVersion,
            AgentTain = string.IsNullOrWhiteSpace(setup?.AgentTain) ? null : IeIds.Normalize(setup.AgentTain),
        };
    }

    internal static string ReferenceOf(IePayLine line) =>
        line.PayrollRunReference.Length > 0 ? line.PayrollRunReference : IePayrollService.RunReference(line.Frequency, line.TaxYear, line.PeriodNumber, line.RunSequence);

    /// <summary>A line item id from the run reference, the Employment ID (or the employer reference without a PPSN) and the submission count.</summary>
    internal static string LineItemIdFor(string reference, IeReportedDetails details, int count)
    {
        string employment = details.Ppsn.Length > 0 || string.IsNullOrWhiteSpace(details.EmployerReference) ? details.EmploymentId : details.EmployerReference.Trim();
        return $"{reference}-{employment}-{count.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>The details the employee's payslip goes with now: the start date on the first pay of a new employment, the leave date on the final pay and after it, the director marker on the first pay and on a change.</summary>
    internal static IeReportedDetails Fresh(CompanyData data, PayRun run, PayRunLine line, Employee? employee)
    {
        IeEmployee? ie = employee?.Ie;
        IePayLine pay = line.Ie!;
        string ppsn = IeIds.Normalize(ie?.Ppsn);
        List<PayRunLine> earlier = EarlierLines(data, run, line.EmployeeId, employee?.StartDate);
        bool first = earlier.Count == 0;

        DateTime? start = first && employee?.StartDate is { } started && started.Date >= new DateTime(pay.TaxYear, 1, 1) && ie?.EarlierIn(pay.TaxYear) == null
            ? started.Date
            : null;
        DateTime? lastDay = ie?.Leaving?.LastDay.Date ?? employee?.EndDate?.Date;
        DateTime? leave = pay.IsFinal || lastDay < run.PayDate.Date ? lastDay : null;
        IeDirector director = ie?.Director ?? IeDirector.NotDirector;
        IeDirector? before = earlier.LastOrDefault()?.Ie?.Reported?.Director;

        return new IeReportedDetails
        {
            Ppsn = ppsn,
            EmploymentId = ppsn.Length > 0 ? ie!.EmploymentId.Trim() : string.Empty,
            EmployerReference = string.IsNullOrWhiteSpace(ie?.EmployerReference) ? null : ie.EmployerReference.Trim(),
            FirstName = IeFileText.PlainName(ie?.FirstName),
            FamilyName = IeFileText.PlainName(ie?.FamilyName),
            StartDate = start,
            LeaveDate = leave,
            Director = director,
            SendsDirector = director != IeDirector.NotDirector && (first || before != director),
        };
    }

    internal static IePayslip Payslip(CompanyData data, PayRun run, PayRunLine line, Employee? employee, IeReportedDetails details, string lineItemId,
        string? previous = null, string? replaces = null, IReadOnlyList<IePrsiClassWeeks>? correctedWeeks = null)
    {
        IePayLine pay = line.Ie!;
        IeEmployee? ie = employee?.Ie;
        bool linked = details.Ppsn.Length > 0;
        List<IePayLine> earlier = [.. EarlierLines(data, run, line.EmployeeId, employee?.StartDate).Select(l => l.Ie!)];
        HashSet<string> traced = [.. earlier.SelectMany(l => l.Pensions).Select(p => p.TracingNumber.Trim())];

        return new IePayslip(line.EmployeeId, employee != null ? IeRpnFiles.NameOf(employee) : line.EmployeeName)
        {
            LineItemId = lineItemId,
            PreviousLineItemId = previous,
            Details = details,
            AddressLines = linked ? [] : [.. (ie?.AddressLines ?? []).Select(a => a.Trim()).Where(a => a.Length > 0).Take(3)],
            County = linked ? string.Empty : (ie?.County ?? string.Empty).Trim(),
            Eircode = linked ? string.Empty : (ie?.Eircode ?? string.Empty).Trim().ToUpperInvariant(),
            CountryCode = linked ? string.Empty : (ie?.Country ?? string.Empty).Trim().ToUpperInvariant(),
            DateOfBirth = linked ? null : ie?.DateOfBirth?.Date,
            Frequency = pay.Frequency,
            PayPeriod = pay.PeriodNumber,
            NumberOfPayPeriods = pay.Frequency == PayFrequency.Monthly || pay.PeriodsInYear == 0 ? null : pay.PeriodsInYear,
            RpnNumber = pay.Rpn is { RpnNumber.Length: > 0 } rpn ? rpn.RpnNumber.Trim() : null,
            TaxCredits = pay.Tax.CumulativeCredits,
            StandardRateCutOff = pay.Tax.CumulativeCutOff,
            Basis = pay.Basis,
            ExclusionOrder = pay.Rpn?.ExclusionOrder ?? false,
            PayDate = run.PayDate.Date,
            GrossPay = pay.GrossPay,
            PayForIncomeTax = pay.PayForIncomeTax,
            IncomeTax = pay.Tax.Tax,
            PayForPrsi = pay.PayForPrsi,
            PrsiExempt = pay.Prsi.Exempt,
            PrsiExemptReason = pay.Prsi.Exempt ? pay.Prsi.ExemptReason : null,
            PrsiClasses = correctedWeeks ?? ClassWeeks(pay.Prsi),
            EmployeePrsi = pay.Prsi.Employee,
            EmployerPrsi = pay.Prsi.Employer,
            PayForUsc = pay.PayForUsc,
            UscStatus = pay.Usc.Status,
            Usc = pay.Usc.Usc,
            Lpt = pay.Lpt,
            GrossMedicalInsurance = pay.Benefits.Where(b => b.Kind == IeBenefitKind.MedicalInsurance).Sum(b => b.Amount),
            TaxableBenefits = pay.NotionalPay,
            EmployeeRbs = Pension(pay, IePensionType.Occupational, employee: true),
            EmployerRbs = Pension(pay, IePensionType.Occupational, employee: false) + Pension(pay, IePensionType.Avc, employee: false),
            EmployeePrsa = Pension(pay, IePensionType.Prsa, employee: true),
            EmployerPrsa = Pension(pay, IePensionType.Prsa, employee: false),
            EmployeeRac = Pension(pay, IePensionType.Rac, employee: true),
            EmployeeAvc = Pension(pay, IePensionType.Avc, employee: true),
            EmployeePepp = Pension(pay, IePensionType.Pepp, employee: true),
            EmployerPepp = Pension(pay, IePensionType.Pepp, employee: false),
            TracingNumbers = [.. pay.Pensions.Select(p => p.TracingNumber.Trim()).Where(t => t.Length > 0 && !traced.Contains(t)).Distinct()],
            Replaces = replaces,
            EmploymentStart = employee?.StartDate?.Date,
            CorrectedWeeks = correctedWeeks,
            Line = line,
        };
    }

    /// <summary>The employee's lines in other runs that stand, paid before this run in the same employment, earliest first.</summary>
    internal static List<PayRunLine> EarlierLines(CompanyData data, PayRun run, string employeeId, DateTime? startDate)
    {
        DateTime order = run.ApprovedAt ?? run.CreatedAt;
        return
        [
            .. data.PayRuns
                .Where(r => r.Id != run.Id && IePayrollService.Stands(r) && (startDate == null || r.PayDate.Date >= startDate.Value.Date)
                            && (r.PayDate.Date < run.PayDate.Date || r.PayDate.Date == run.PayDate.Date && (r.ApprovedAt ?? r.CreatedAt) < order))
                .OrderBy(r => r.PayDate)
                .ThenBy(r => r.ApprovedAt ?? r.CreatedAt)
                .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Ie != null)),
        ];
    }

    private static void Stamp(IePayslip payslip, int count)
    {
        IePayLine line = payslip.Line.Ie!;
        line.LineItemId = payslip.LineItemId;
        line.PreviousLineItemId = payslip.Replaces;
        line.SubmissionCount = count;
        line.Reported = payslip.Details;
        if (payslip.CorrectedWeeks is not { Count: > 0 } weeks)
            return;

        IePrsiWeekLine total = new()
        {
            Pay = line.Prsi.Weeks.Sum(w => w.Pay),
            Employee = line.Prsi.Weeks.Sum(w => w.Employee),
            Employer = line.Prsi.Weeks.Sum(w => w.Employer),
            Credit = line.Prsi.Weeks.Sum(w => w.Credit),
        };
        // A correction restates the class and weeks only; the PRSI paid stays on the first subclass as the run worked it out.
        line.Prsi.Weeks =
        [
            .. weeks.Select((w, i) => i == 0
                ? new IePrsiWeekLine { Subclass = w.PrsiClass, Weeks = w.Weeks, Pay = total.Pay, Employee = total.Employee, Employer = total.Employer, Credit = total.Credit }
                : new IePrsiWeekLine { Subclass = w.PrsiClass, Weeks = w.Weeks }),
        ];
    }

    private static IEnumerable<IeSubmissionProblem> PayslipProblems(IePayslip p)
    {
        IeReportedDetails d = p.Details;
        if (d.Ppsn.Length > 0)
        {
            if (!IeIds.IsPpsn(d.Ppsn))
                yield return Problem(IeSubmissionProblemKind.Ppsn, p);
            if (!IeIds.IsEmploymentId(d.EmploymentId))
                yield return Problem(IeSubmissionProblemKind.EmploymentId, p);
        }
        else
        {
            if (d.EmployerReference is not { Length: > 0 and <= 50 })
                yield return Problem(IeSubmissionProblemKind.EmployerReference, p);
            if (p.DateOfBirth == null)
                yield return Problem(IeSubmissionProblemKind.DateOfBirth, p);
            if (p.AddressLines.Count == 0)
                yield return Problem(IeSubmissionProblemKind.Address, p);
            if (p.Eircode.Length > 0 && !EircodePattern().IsMatch(p.Eircode))
                yield return Problem(IeSubmissionProblemKind.Eircode, p, p.Eircode);
            if (p.CountryCode.Length > 0 && !CountryPattern().IsMatch(p.CountryCode))
                yield return Problem(IeSubmissionProblemKind.CountryCode, p, p.CountryCode);
        }

        if (d.FirstName.Length == 0 || d.FamilyName.Length == 0)
            yield return Problem(IeSubmissionProblemKind.Name, p);
        else if (!NameFits(d.FirstName) || !NameFits(d.FamilyName))
            yield return Problem(IeSubmissionProblemKind.NameCharacters, p);
        if (!IeFileText.IsReference(p.LineItemId, 50))
            yield return Problem(IeSubmissionProblemKind.LineItemId, p, p.LineItemId);
        if (d.LeaveDate is { } leave && (d.StartDate ?? p.EmploymentStart) is { } start && leave.Date < start.Date)
            yield return Problem(IeSubmissionProblemKind.LeaveBeforeStart, p, leave.Date, start.Date);

        int weeks = p.PrsiClasses.Sum(c => c.Weeks);
        if (weeks > MaxInsurableWeeks)
            yield return Problem(IeSubmissionProblemKind.PrsiWeeks, p, weeks, MaxInsurableWeeks);
        foreach (string tracing in p.TracingNumbers.Where(t => !TracingPattern().IsMatch(t)))
            yield return Problem(IeSubmissionProblemKind.TracingNumber, p, tracing);

        if (p.GrossPay < p.PayForIncomeTax)
            yield return Problem(IeSubmissionProblemKind.GrossBelowPayForIncomeTax, p);
        if (p.GrossPay < p.PayForUsc)
            yield return Problem(IeSubmissionProblemKind.GrossBelowPayForUsc, p);
        if (p.PayForUsc < p.PayForIncomeTax)
            yield return Problem(IeSubmissionProblemKind.UscPayBelowTaxPay, p);
        if (p.Basis == IeTaxBasis.Emergency && p.PayForIncomeTax > 0m && p.IncomeTax <= 0m && p.Line.Ie!.Rpn?.ExclusionOrder != true)
            yield return Problem(IeSubmissionProblemKind.EmergencyWithNoTax, p);
        if ((p.UscStatus == IeUscStatus.Exempt || p.Line.Ie!.Rpn?.UscStatus == IeUscStatus.Exempt) && p.Usc > 0m)
            yield return Problem(IeSubmissionProblemKind.UscOnExemptEmployee, p, p.Usc);
    }

    private static IeSubmissionProblem Problem(IeSubmissionProblemKind kind, IePayslip payslip, params object[] more) =>
        new(kind, payslip.EmployeeId, [payslip.Name, .. more]);

    private static bool NameFits(string name) => name.Length <= 100 && IeFileText.RevenueNameAllowed(name);

    /// <summary>The line's insurable weeks per subclass as the payslip reports them.</summary>
    internal static IReadOnlyList<IePrsiClassWeeks> ClassWeeks(IePrsiWorking prsi)
    {
        if (prsi.Exempt && prsi.ExemptReason is IePrsiExemptReason.A1PortableDocument or IePrsiExemptReason.CertificateOfCoverage or IePrsiExemptReason.PostedWorkerOtherNotification)
            return [];

        List<IePrsiClassWeeks> weeks =
        [
            .. prsi.Weeks
                .Where(w => w.Subclass.Trim().Length > 0)
                .GroupBy(w => w.Subclass.Trim().ToUpperInvariant())
                .Select(g => new IePrsiClassWeeks(g.Key, g.Sum(w => w.Weeks))),
        ];
        // A payslip with no insurable week, such as a nil pay with a leave date, still names its class, as Revenue's own example does.
        return weeks.Count > 0 ? weeks : [new IePrsiClassWeeks(prsi.Class == IePrsiClass.M ? "M" : prsi.Class + "0", 0)];
    }

    private static decimal Pension(IePayLine pay, IePensionType type, bool employee) =>
        pay.Pensions.Where(p => p.Type == type).Sum(p => employee ? p.Employee : p.Employer);

    private static JsonObject PayslipJson(IePayslip p)
    {
        IeReportedDetails d = p.Details;
        var json = new JsonObject { ["lineItemID"] = p.LineItemId };
        if (p.PreviousLineItemId != null)
            json["previousLineItemID"] = p.PreviousLineItemId;
        if (d.Ppsn.Length > 0)
            json["employeeID"] = new JsonObject { ["employeePpsn"] = d.Ppsn, ["employmentID"] = d.EmploymentId };
        if (d.EmployerReference != null)
            json["employerReference"] = d.EmployerReference;
        json["name"] = new JsonObject { ["firstName"] = d.FirstName, ["familyName"] = d.FamilyName };
        if (d.Ppsn.Length == 0)
        {
            var address = new JsonObject { ["addressLines"] = new JsonArray([.. p.AddressLines.Select(a => (JsonNode)new JsonObject { ["addressLine"] = a })]) };
            if (p.County.Length > 0)
                address["county"] = p.County;
            if (p.Eircode.Length > 0)
                address["eircode"] = p.Eircode;
            if (p.CountryCode.Length > 0)
                address["countryCode"] = p.CountryCode;
            json["address"] = address;
            if (p.DateOfBirth is { } born)
                json["dateOfBirth"] = IeFileText.Date(born);
        }
        if (d.StartDate is { } start)
            json["startDate"] = IeFileText.Date(start);
        if (d.LeaveDate is { } leave)
            json["leaveDate"] = IeFileText.Date(leave);
        if (d.SendsDirector)
            json["director"] = d.Director == IeDirector.Proprietary ? "PROPRIETARY" : "NON_PROPRIETARY";

        json["payFrequency"] = FrequencyName(p.Frequency);
        json["payPeriod"] = p.PayPeriod;
        if (p.NumberOfPayPeriods is { } periods)
            json["numberOfPayPeriods"] = periods;
        if (p.RpnNumber != null)
        {
            json["rpnNumber"] = p.RpnNumber;
        }
        else
        {
            json["taxCredits"] = IeFileText.Cents(p.TaxCredits);
            json["taxRates"] = new JsonArray(new JsonObject { ["index"] = 1, ["rateCutOff"] = IeFileText.Cents(p.StandardRateCutOff) });
        }
        json["incomeTaxCalculationBasis"] = p.Basis switch
        {
            IeTaxBasis.Week1 => "WEEK_1",
            IeTaxBasis.Emergency => "EMERGENCY",
            _ => "CUMULATIVE",
        };
        json["exclusionOrder"] = p.ExclusionOrder;
        json["payDate"] = IeFileText.Date(p.PayDate);
        json["grossPay"] = IeFileText.Cents(p.GrossPay);
        json["payForIncomeTax"] = IeFileText.Cents(p.PayForIncomeTax);
        json["incomeTaxPaid"] = IeFileText.Cents(p.IncomeTax);
        json["payForEmployeePRSI"] = IeFileText.Cents(p.PayForPrsi);
        json["payForEmployerPRSI"] = IeFileText.Cents(p.PayForPrsi);
        json["prsiExempt"] = p.PrsiExempt;
        if (p.PrsiExempt && p.PrsiExemptReason is { } reason)
            json["prsiExemptionReason"] = ExemptionName(reason);
        if (p.PrsiClasses.Count > 0)
            json["prsiClassDetails"] = new JsonArray([.. p.PrsiClasses.Select(c => (JsonNode)new JsonObject { ["prsiClass"] = c.PrsiClass, ["insurableWeeks"] = c.Weeks })]);
        json["employeePRSIPaid"] = IeFileText.Cents(p.EmployeePrsi);
        json["employerPRSIPaid"] = IeFileText.Cents(p.EmployerPrsi);
        json["payForUSC"] = IeFileText.Cents(p.PayForUsc);
        json["uscStatus"] = p.UscStatus == IeUscStatus.Exempt ? "EXEMPT" : "ORDINARY";
        json["uscPaid"] = IeFileText.Cents(p.Usc);
        json["lptDeducted"] = IeFileText.Cents(p.Lpt);
        json["grossMedicalInsurance"] = IeFileText.Cents(p.GrossMedicalInsurance);
        json["taxableBenefits"] = IeFileText.Cents(p.TaxableBenefits);
        if (p.TracingNumbers.Count > 0)
            json["pensionTracingNumbers"] = new JsonArray([.. p.TracingNumbers.Select(t => (JsonNode)new JsonObject { ["pensionTracingNumber"] = t })]);
        json["employerRBS"] = IeFileText.Cents(p.EmployerRbs);
        json["employeeRBS"] = IeFileText.Cents(p.EmployeeRbs);
        json["employerPRSA"] = IeFileText.Cents(p.EmployerPrsa);
        json["employeePRSA"] = IeFileText.Cents(p.EmployeePrsa);
        json["employeeRAC"] = IeFileText.Cents(p.EmployeeRac);
        json["employeeAVC"] = IeFileText.Cents(p.EmployeeAvc);
        json["employerPEPP"] = IeFileText.Cents(p.EmployerPepp);
        json["employeePEPP"] = IeFileText.Cents(p.EmployeePepp);
        return json;
    }

    private static string ExemptionName(IePrsiExemptReason reason) => reason switch
    {
        IePrsiExemptReason.A1PortableDocument => "A_1_PORTABLE_DOCUMENT",
        IePrsiExemptReason.CertificateOfCoverage => "CERTIFICATE_OF_COVERAGE",
        IePrsiExemptReason.PostedWorkerOtherNotification => "POSTED_WORKER_OTHER_NOTIFICATION",
        IePrsiExemptReason.FamilyMember => "FAMILY_MEMBER",
        IePrsiExemptReason.Under16 => "UNDER_16",
        IePrsiExemptReason.SocialWelfareScheme => "SOCIAL_WELFARE_SCHEME",
        _ => "OTHER",
    };
}
