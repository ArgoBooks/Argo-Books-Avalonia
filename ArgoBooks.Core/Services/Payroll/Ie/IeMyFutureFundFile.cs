using System.Globalization;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

public enum IeMffProblemKind
{
    NoEmployerNumber,
    EmployerNumber,
    AgentTain,
    RunReference,
    Ppsn,
    EmploymentId,
    Name,
    AepnNumber,
    AepnDownload,
    Negative,
    NoLink,
    ExitDateAndReason,
    Duplicate,
    TooMany,
    TooLateChange,
    TooLateDelete,
}

/// <summary>Something that stops the contribution file being written, with the employee it is about when there is one.</summary>
public sealed record IeMffProblem(IeMffProblemKind Kind, string? EmployeeId, IReadOnlyList<object> Args);

/// <summary>One employment's line in the contribution file, which is also what the portal asks for when the figures are typed in.</summary>
public sealed record IeMffContributionLine(string EmployeeId, string Name)
{
    public string FirstName { get; init; } = string.Empty;

    public string FamilyName { get; init; } = string.Empty;

    /// <summary>The full PPSN, which the file carries and the window masks.</summary>
    public string Ppsn { get; init; } = string.Empty;

    public string EmploymentId { get; init; } = string.Empty;

    public string LineItemId { get; init; } = string.Empty;

    /// <summary>The line this one replaces in a change before the deadline.</summary>
    public string? PreviousLineItemId { get; init; }

    public string AepnNumber { get; init; } = string.Empty;

    public DateTime? AepnDownloadedAt { get; init; }

    public DateTime PayDate { get; init; }

    public PayFrequency Frequency { get; init; }

    public decimal Gross { get; init; }

    public decimal Employee { get; init; }

    public decimal Employer { get; init; }

    /// <summary>The employee's share net pay couldn't cover, sent with INPA.</summary>
    public decimal Shortfall { get; init; }

    /// <summary>INPA, PAADJ or ROEED; null for an ordinary line.</summary>
    public string? PayReason { get; init; }

    public int? LinkTaxYear { get; init; }

    public string? LinkPayrollRunReference { get; init; }

    public string? LinkLineItemId { get; init; }

    public DateTime? ExitDate { get; init; }

    /// <summary>The line takes away an exit date sent in error.</summary>
    public bool RemovesExitDate => PayReason == IeMyFutureFund.RemoveExitDate;

    /// <summary>The line's exit date and reason are wanted but the line already carries INPA or PAADJ.</summary>
    internal bool ReasonClash { get; init; }

    internal PayRunLine Line { get; init; } = null!;
}

/// <summary>One MyFutureFund contribution file for a pay run: the first, a change before the deadline, or one that deletes a voided run's lines.</summary>
public sealed record IeMffSubmission(string RunId, int TaxYear, string EmployerRegistrationNumber, string PayrollRunReference, int FileNumber, DateTime PayDate, PayFrequency Frequency, DateTime MadeAt)
{
    public string SubmissionId => $"{PayrollRunReference}-{FileNumber}";

    public string SoftwareVersion { get; init; } = string.Empty;

    public string? AgentTain { get; init; }

    public IReadOnlyList<IeMffContributionLine> Lines { get; init; } = [];

    public IReadOnlyList<string> LineItemIdsToDelete { get; init; } = [];

    /// <summary>When NAERSA stops taking changes to the pay date, in Irish time.</summary>
    public DateTime AlterationsCloseAt { get; init; }

    /// <summary>A file after one already uploaded for the run.</summary>
    public bool IsChange => FileNumber > 1;

    public bool IsDeletion => LineItemIdsToDelete.Count > 0;

    public decimal TotalEmployee => Lines.Sum(l => l.Employee);

    public decimal TotalEmployer => Lines.Sum(l => l.Employer);

    public decimal Total => TotalEmployee + TotalEmployer;

    public string FileName => $"MyFutureFund-{EmployerRegistrationNumber}-{SubmissionId}.json";

    internal IReadOnlyList<PayRunLine> DeletedLines { get; init; } = [];
}

/// <summary>A contribution file marked as uploaded, which can be taken back and put back.</summary>
public sealed class IeMffUploaded
{
    private readonly CompanyData _data;
    private readonly bool _hadRecords;
    private readonly IeMffFile? _before;
    private readonly IReadOnlyList<(IePayLine Line, LineState Before, LineState After)> _lines;

    internal IeMffUploaded(CompanyData data, IeMffFile record, IeMffFile? before, IReadOnlyList<(IePayLine, LineState, LineState)> lines, bool hadRecords)
    {
        _data = data;
        Record = record;
        _before = before;
        _lines = lines;
        _hadRecords = hadRecords;
    }

    /// <summary>The file as the filing records log it.</summary>
    public IeMffFile Record { get; }

    public void Undo()
    {
        foreach ((IePayLine line, LineState before, _) in _lines)
            before.Set(line);

        if (_data.IePayrollFilings is not { } records)
            return;
        int at = records.MffFiles.FindIndex(f => f.RunId == Record.RunId && f.SubmissionId == Record.SubmissionId);
        if (at >= 0)
        {
            if (_before != null)
                records.MffFiles[at] = _before;
            else
                records.MffFiles.RemoveAt(at);
        }
        if (records.IsEmpty && !_hadRecords)
            _data.IePayrollFilings = null;
    }

    public void Redo()
    {
        foreach ((IePayLine line, _, LineState after) in _lines)
            after.Set(line);

        IePayrollFilingRecords records = _data.IePayrollFilings ??= new IePayrollFilingRecords();
        int at = records.MffFiles.FindIndex(f => f.RunId == Record.RunId && f.SubmissionId == Record.SubmissionId);
        if (at >= 0)
            records.MffFiles[at] = Record;
        else
            records.MffFiles.Add(Record);
    }

    internal sealed record LineState(string? LineItemId, DateTime? ExitDate, string? ReasonCode)
    {
        public static LineState Of(IePayLine line) => new(line.MffLineItemId, line.MyFutureFund?.ExitDate, line.MyFutureFund?.ReasonCode);

        public void Set(IePayLine line)
        {
            line.MffLineItemId = LineItemId;
            if (line.MyFutureFund is { } mff)
            {
                mff.ExitDate = ExitDate;
                mff.ReasonCode = ReasonCode;
            }
        }
    }
}

/// <summary>NAERSA's updatecontributions file for a pay run, its changes before 18:30 and the deletion of a voided run (design 7.3).</summary>
public static class IeMyFutureFundFile
{
    public const string RequestType = "submission";

    /// <summary>NAERSA takes up to 12,000 lines in one file.</summary>
    public const int MaxLines = 12000;

    public const string RunReferenceSentence = "The pay run reference {0} doesn't fit NAERSA's file, which takes up to 50 letters, digits, underscores and hyphens.";

    public const string NameSentence = "NAERSA's file takes a first name and a family name of up to 50 characters each. Check {0}'s name in the employee's details.";

    public const string AepnNumberSentence = "{0}'s AEPN number {1} isn't one NAERSA's file takes. Import the AEPN again.";

    public const string AepnDownloadSentence = "{0}'s AEPN has no download time. Import the AEPN again.";

    public const string NegativeSentence = "{0}'s contributions are below zero, which NAERSA's file doesn't take.";

    public const string NoLinkSentence = "{0}'s catch-up contribution goes back to a pay whose MyFutureFund file isn't marked as uploaded. Mark that file as uploaded first.";

    public const string ExitDateAndReasonSentence = "{0}'s exit date needs taking away, but the line already carries reason {1}. Ask NAERSA to remove the exit date.";

    public const string TooManySentence = "NAERSA takes up to {0} lines in one file.";

    public const string TooLateChangeSentence = "NAERSA took changes to this pay date until {1} on {0}. The change goes in the next pay run's file.";

    public const string TooLateDeleteSentence = "NAERSA took changes to this pay date until {1} on {0}. Contact NAERSA about the contributions already sent for it.";

    public const string LateSentence = "Not uploaded by 18:30. Upload it now; NAERSA may charge interest on late contributions.";

    /// <summary>NAERSA's deadline on the pay date, in Irish time, when the rate file gives none.</summary>
    public static readonly TimeSpan DefaultDeadline = new(18, 30, 0);

    /// <summary>The file the run needs next; null when nothing is due: a draft, nobody enrolled, or an uploaded file with nothing changed since.</summary>
    /// <param name="madeAt">Now, in Irish time.</param>
    /// <param name="changed">Employees whose PPSN, Employment ID or name was corrected after the file was uploaded, so their lines go again.</param>
    /// <param name="deadline">The pay date deadline from the year's rate file.</param>
    public static IeMffSubmission? For(CompanyData data, PayRun run, DateTime madeAt, string softwareVersion, IEnumerable<string>? changed = null, TimeSpan? deadline = null)
    {
        if (run.VoidsPayRunId is { Length: > 0 } voided)
            return data.PayRuns.FirstOrDefault(r => r.Id == voided) is { } original ? For(data, original, madeAt, softwareVersion, changed, deadline) : null;

        List<PayRunLine> lines = [.. run.Lines.Where(l => l.Ie != null)];
        if (run.Status == PayRunStatus.Draft || lines.Count == 0)
            return null;

        TimeSpan cutOff = deadline ?? DefaultDeadline;
        IePayLine first = lines[0].Ie!;
        int uploaded = UploadedFiles(data, run.Id).Select(f => FileNumberOf(f.SubmissionId, first.PayrollRunReference)).DefaultIfEmpty(0).Max();
        IePayrollSetup? setup = data.Settings.Company.IePayroll;
        var submission = new IeMffSubmission(run.Id, first.TaxYear, IeIds.Normalize(setup?.EmployerRegistrationNumber), first.PayrollRunReference,
            uploaded + 1, run.PayDate.Date, first.Frequency, madeAt)
        {
            SoftwareVersion = softwareVersion,
            AgentTain = string.IsNullOrWhiteSpace(setup?.AgentTain) ? null : setup.AgentTain.Trim().ToUpperInvariant(),
            AlterationsCloseAt = AlterationsCloseAt(data, run, cutOff),
        };

        if (run.Status == PayRunStatus.Void)
        {
            List<PayRunLine> sent = [.. lines.Where(l => l.Ie!.MffLineItemId != null)];
            return uploaded == 0 || sent.Count == 0
                ? null
                : submission with { LineItemIdsToDelete = [.. sent.Select(l => l.Ie!.MffLineItemId!)], DeletedLines = sent };
        }

        HashSet<string> again = [.. changed ?? []];
        var file = new List<IeMffContributionLine>();
        foreach (PayRunLine line in lines.Where(l => l.Ie!.MyFutureFund != null))
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            IeMffContributionLine entry = Entry(data, run, line, employee, submission, madeAt, cutOff);
            if (uploaded == 0)
            {
                file.Add(entry);
                continue;
            }

            IeMffLine mff = line.Ie!.MyFutureFund!;
            DateTime? sentExit = mff.ReasonCode == IeMyFutureFund.RemoveExitDate ? null : mff.ExitDate?.Date;
            if (line.Ie.MffLineItemId == null || entry.ExitDate?.Date != sentExit || entry.RemovesExitDate || again.Contains(line.EmployeeId))
                file.Add(entry with { PreviousLineItemId = line.Ie.MffLineItemId });
        }

        return file.Count == 0 ? null : submission with { Lines = file };
    }

    /// <summary>What stops the file being written; empty when it can be.</summary>
    public static IReadOnlyList<IeMffProblem> Problems(IeMffSubmission submission)
    {
        var problems = new List<IeMffProblem>();
        if (submission.EmployerRegistrationNumber.Length == 0)
            problems.Add(new IeMffProblem(IeMffProblemKind.NoEmployerNumber, null, []));
        else if (!IeIds.IsEmployerNumber(submission.EmployerRegistrationNumber))
            problems.Add(new IeMffProblem(IeMffProblemKind.EmployerNumber, null, [submission.EmployerRegistrationNumber]));
        if (submission.AgentTain != null && !IeFileText.IsTain(submission.AgentTain))
            problems.Add(new IeMffProblem(IeMffProblemKind.AgentTain, null, [submission.AgentTain]));
        if (!IeFileText.IsReference(submission.SubmissionId, 50))
            problems.Add(new IeMffProblem(IeMffProblemKind.RunReference, null, [submission.PayrollRunReference]));
        if (submission.Lines.Count > MaxLines)
            problems.Add(new IeMffProblem(IeMffProblemKind.TooMany, null, [MaxLines]));
        if (submission.IsChange && submission.MadeAt >= submission.AlterationsCloseAt)
        {
            problems.Add(new IeMffProblem(submission.IsDeletion ? IeMffProblemKind.TooLateDelete : IeMffProblemKind.TooLateChange, null,
                [submission.AlterationsCloseAt.Date, submission.AlterationsCloseAt.ToString("HH:mm", CultureInfo.InvariantCulture)]));
        }

        foreach (IeMffContributionLine line in submission.Lines)
        {
            if (!IeIds.IsPpsn(line.Ppsn))
                problems.Add(new IeMffProblem(IeMffProblemKind.Ppsn, line.EmployeeId, [line.Name]));
            if (!IeIds.IsEmploymentId(line.EmploymentId))
                problems.Add(new IeMffProblem(IeMffProblemKind.EmploymentId, line.EmployeeId, [line.Name]));
            if (line.FirstName.Length is 0 or > 50 || line.FamilyName.Length is 0 or > 50)
                problems.Add(new IeMffProblem(IeMffProblemKind.Name, line.EmployeeId, [line.Name]));
            if (AepnNumberOf(line.AepnNumber) == null)
                problems.Add(new IeMffProblem(IeMffProblemKind.AepnNumber, line.EmployeeId, [line.Name, line.AepnNumber]));
            if (line.AepnDownloadedAt == null)
                problems.Add(new IeMffProblem(IeMffProblemKind.AepnDownload, line.EmployeeId, [line.Name]));
            if (line.Employee < 0m || line.Employer < 0m)
                problems.Add(new IeMffProblem(IeMffProblemKind.Negative, line.EmployeeId, [line.Name]));
            if (line.PayReason == IeMyFutureFund.PayAdjustment && (line.LinkTaxYear == null || string.IsNullOrEmpty(line.LinkPayrollRunReference) || string.IsNullOrEmpty(line.LinkLineItemId)))
                problems.Add(new IeMffProblem(IeMffProblemKind.NoLink, line.EmployeeId, [line.Name]));
            if (line.ReasonClash)
                problems.Add(new IeMffProblem(IeMffProblemKind.ExitDateAndReason, line.EmployeeId, [line.Name, line.PayReason ?? string.Empty]));
        }

        foreach (IGrouping<(string, string), IeMffContributionLine> twice in submission.Lines.GroupBy(l => (l.Ppsn, l.EmploymentId)).Where(g => g.Count() > 1))
            problems.Add(new IeMffProblem(IeMffProblemKind.Duplicate, twice.First().EmployeeId, [string.Join(", ", twice.Select(l => l.Name))]));

        return problems;
    }

    /// <summary>The English sentence for a problem, with {0} and on for its arguments.</summary>
    public static string Sentence(IeMffProblem problem) => problem.Kind switch
    {
        IeMffProblemKind.NoEmployerNumber => IeRpnFiles.NoEmployerNumberSentence,
        IeMffProblemKind.EmployerNumber => IeRpnFiles.EmployerNumberSentence,
        IeMffProblemKind.AgentTain => IeRpnFiles.AgentTainSentence,
        IeMffProblemKind.RunReference => RunReferenceSentence,
        IeMffProblemKind.Ppsn => IeRpnFiles.PpsnSentence,
        IeMffProblemKind.EmploymentId => IeRpnFiles.EmploymentIdSentence,
        IeMffProblemKind.Name => NameSentence,
        IeMffProblemKind.AepnNumber => AepnNumberSentence,
        IeMffProblemKind.AepnDownload => AepnDownloadSentence,
        IeMffProblemKind.Negative => NegativeSentence,
        IeMffProblemKind.NoLink => NoLinkSentence,
        IeMffProblemKind.ExitDateAndReason => ExitDateAndReasonSentence,
        IeMffProblemKind.Duplicate => IeRpnFiles.DuplicateSentence,
        IeMffProblemKind.TooMany => TooManySentence,
        IeMffProblemKind.TooLateChange => TooLateChangeSentence,
        IeMffProblemKind.TooLateDelete => TooLateDeleteSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };

    /// <summary>The file's JSON, as NAERSA's updatecontributions schema lays it out.</summary>
    /// <exception cref="ArgumentException">The submission has problems.</exception>
    public static string Write(IeMffSubmission submission)
    {
        if (Problems(submission).FirstOrDefault() is { } problem)
            throw new ArgumentException("The MyFutureFund file can't be written: " + problem.Kind, nameof(submission));

        var body = new JsonObject();
        if (submission.Lines.Count > 0 || !submission.IsDeletion)
            body["contributionDataset"] = new JsonArray([.. submission.Lines.Select(LineJson)]);
        if (submission.IsDeletion)
            body["lineItemIDsToDelete"] = new JsonArray([.. submission.LineItemIdsToDelete.Select(id => (JsonNode)JsonValue.Create(id))]);

        var data = new JsonObject
        {
            ["requestType"] = RequestType,
            ["taxYear"] = submission.TaxYear,
            ["employerReg"] = submission.EmployerRegistrationNumber,
            ["payrollRunReference"] = submission.PayrollRunReference,
            ["submissionID"] = submission.SubmissionId,
            ["softwareUsed"] = IeFileText.SoftwareUsed,
            ["softwareVersion"] = submission.SoftwareVersion,
        };
        if (submission.AgentTain != null)
            data["agentTAIN"] = submission.AgentTain;
        data["fileDate"] = IeFileText.Date(submission.MadeAt);
        data["contributionRequestBody"] = body;

        return IeFileText.Write(new JsonObject { ["data"] = data });
    }

    /// <summary>Logs a downloaded file in the filing records, replacing an earlier download of the same file not yet uploaded.</summary>
    public static IeMffFile Record(CompanyData data, IeMffSubmission submission)
    {
        IePayrollFilingRecords records = data.IePayrollFilings ??= new IePayrollFilingRecords();
        var record = new IeMffFile { RunId = submission.RunId, SubmissionId = submission.SubmissionId, FileName = submission.FileName, MadeAt = submission.MadeAt };
        int at = records.MffFiles.FindIndex(f => f.RunId == submission.RunId && f.SubmissionId == submission.SubmissionId);
        if (at >= 0)
            records.MffFiles[at] = record with { UploadedAt = records.MffFiles[at].UploadedAt };
        else
            records.MffFiles.Add(record);
        return records.MffFiles[at >= 0 ? at : records.MffFiles.Count - 1];
    }

    /// <summary>Marks the file as uploaded to the portal, or typed into it, and stores its line item ids and exit dates on the lines.</summary>
    /// <param name="uploadedAt">When it was uploaded, in Irish time.</param>
    public static IeMffUploaded MarkUploaded(CompanyData data, IeMffSubmission submission, DateTime uploadedAt)
    {
        IeMffFile? before = data.IePayrollFilings?.MffFiles.FirstOrDefault(f => f.RunId == submission.RunId && f.SubmissionId == submission.SubmissionId);
        IeMffFile record = (before ?? new IeMffFile { RunId = submission.RunId, SubmissionId = submission.SubmissionId, FileName = submission.FileName, MadeAt = submission.MadeAt })
            with { UploadedAt = uploadedAt };

        var lines = new List<(IePayLine, IeMffUploaded.LineState, IeMffUploaded.LineState)>();
        foreach (IeMffContributionLine sent in submission.Lines)
        {
            IePayLine line = sent.Line.Ie!;
            string? reason = sent.RemovesExitDate ? IeMyFutureFund.RemoveExitDate : line.MyFutureFund?.ReasonCode;
            lines.Add((line, IeMffUploaded.LineState.Of(line), new IeMffUploaded.LineState(sent.LineItemId, sent.ExitDate, reason)));
        }
        foreach (PayRunLine deleted in submission.DeletedLines)
        {
            IePayLine line = deleted.Ie!;
            lines.Add((line, IeMffUploaded.LineState.Of(line), IeMffUploaded.LineState.Of(line) with { LineItemId = null }));
        }

        var uploaded = new IeMffUploaded(data, record, before, lines, data.IePayrollFilings != null);
        uploaded.Redo();
        return uploaded;
    }

    /// <summary>The run's file is due and not marked as uploaded after the deadline on the pay date, which IE12's late line shows.</summary>
    /// <param name="now">Now, in Irish time.</param>
    public static bool IsLate(CompanyData data, PayRun run, DateTime now, TimeSpan? deadline = null) =>
        run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 }
        && run.Lines.Any(l => l.Ie?.MyFutureFund != null)
        && !UploadedFiles(data, run.Id).Any()
        && now >= run.PayDate.Date + (deadline ?? DefaultDeadline);

    /// <summary>When NAERSA stops taking changes and deletions for the run, in Irish time: the deadline on the pay date, or on the day the first file arrived when that was later.</summary>
    public static DateTime AlterationsCloseAt(CompanyData data, PayRun run, TimeSpan? deadline = null)
    {
        DateTime? received = UploadedFiles(data, run.Id).Select(f => (DateTime?)f.UploadedAt!.Value.Date).Min();
        DateTime day = received is { } on && on > run.PayDate.Date ? on : run.PayDate.Date;
        return day + (deadline ?? DefaultDeadline);
    }

    /// <summary>Irish time, which NAERSA's deadlines are in, for a UTC time.</summary>
    public static DateTime IrishTime(DateTime utc)
    {
        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Dublin");
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time");
        }
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    /// <summary>The run's files marked as uploaded.</summary>
    public static IEnumerable<IeMffFile> UploadedFiles(CompanyData data, string runId) =>
        data.IePayrollFilings?.MffFiles.Where(f => f.RunId == runId && f.UploadedAt != null) ?? [];

    private static IeMffContributionLine Entry(CompanyData data, PayRun run, PayRunLine line, Employee? employee, IeMffSubmission submission, DateTime madeAt, TimeSpan cutOff)
    {
        IePayLine pay = line.Ie!;
        IeMffLine mff = pay.MyFutureFund!;
        IeEmployee? ie = employee?.Ie;
        string employmentId = ie?.EmploymentId.Trim() ?? string.Empty;
        DateTime? leaving = ie?.Leaving?.LastDay.Date;

        DateTime? exit = null;
        bool remove = false;
        DateTime? sentHere = pay.MffLineItemId != null && mff.ReasonCode != IeMyFutureFund.RemoveExitDate ? mff.ExitDate?.Date : null;
        if (pay.IsFinal || mff.ExitDate != null)
        {
            exit = leaving;
            remove = exit == null && sentHere != null;
        }
        else if (employee != null && pay.MffLineItemId == null && SentExitDate(data, run, employee.Id, madeAt, cutOff) is { } standing && standing != leaving)
        {
            exit = leaving;
            remove = leaving == null;
        }

        string? reason = mff.ReasonCode == IeMyFutureFund.RemoveExitDate ? null : mff.ReasonCode;
        bool clash = remove && reason != null;
        if (remove && reason == null)
            reason = IeMyFutureFund.RemoveExitDate;

        return new IeMffContributionLine(line.EmployeeId, employee != null ? IeRpnFiles.NameOf(employee) : line.EmployeeName)
        {
            FirstName = (ie?.FirstName ?? string.Empty).Trim(),
            FamilyName = (ie?.FamilyName ?? string.Empty).Trim(),
            Ppsn = IeIds.Normalize(ie?.Ppsn),
            EmploymentId = employmentId,
            LineItemId = $"{submission.PayrollRunReference}-{employmentId}-{submission.FileNumber}",
            AepnNumber = mff.AepnNumber.Trim(),
            AepnDownloadedAt = mff.AepnDownloadedAt,
            PayDate = run.PayDate.Date,
            Frequency = pay.Frequency,
            Gross = mff.Gross,
            Employee = mff.Employee,
            Employer = mff.Employer,
            Shortfall = mff.Shortfall,
            PayReason = reason,
            LinkTaxYear = reason == IeMyFutureFund.PayAdjustment ? mff.LinkTaxYear : null,
            LinkPayrollRunReference = reason == IeMyFutureFund.PayAdjustment ? mff.LinkPayrollRunReference : null,
            LinkLineItemId = reason == IeMyFutureFund.PayAdjustment ? mff.LinkLineItemId : null,
            ExitDate = exit,
            ReasonClash = clash,
            Line = line,
        };
    }

    // An exit date sent with an earlier pay run whose changes have closed stands until a later file moves or removes it.
    private static DateTime? SentExitDate(CompanyData data, PayRun run, string employeeId, DateTime madeAt, TimeSpan cutOff)
    {
        var latest = data.PayRuns
            .Where(r => r.Id != run.Id && r.Status == PayRunStatus.Approved && r.VoidsPayRunId is not { Length: > 0 } && r.PayDate.Date <= run.PayDate.Date)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Ie is { MffLineItemId: not null, MyFutureFund: not null }).Select(l => (Run: r, Line: l.Ie!)))
            .OrderBy(x => x.Run.PayDate)
            .LastOrDefault();
        if (latest.Line == null || madeAt < AlterationsCloseAt(data, latest.Run, cutOff))
            return null;

        IeMffLine mff = latest.Line.MyFutureFund!;
        return mff.ReasonCode == IeMyFutureFund.RemoveExitDate ? null : mff.ExitDate?.Date;
    }

    private static JsonObject LineJson(IeMffContributionLine line)
    {
        var json = new JsonObject { ["lineItemID"] = line.LineItemId };
        if (line.PreviousLineItemId != null)
            json["previousLineItemID"] = line.PreviousLineItemId;
        json["employeePPSN"] = line.Ppsn;
        json["employmentID"] = line.EmploymentId;
        json["employeeFirstName"] = line.FirstName;
        json["employeeFamilyName"] = line.FamilyName;
        json["aepnNumber"] = AepnNumberOf(line.AepnNumber);
        json["aepnDownloadDateTime"] = line.AepnDownloadedAt!.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        json["payDate"] = IeFileText.Date(line.PayDate);
        json["frequency"] = NaersaName(line.Frequency);
        json["grossPay"] = IeFileText.Cents(line.Gross);
        json["erContribution"] = IeFileText.Cents(line.Employer);
        json["eeContribution"] = IeFileText.Cents(line.Employee);
        if (line.PayReason != null)
            json["payReason"] = line.PayReason;
        if (line.LinkTaxYear is { } year)
        {
            json["linktaxYear"] = year;
            json["linkpayrollRunReference"] = line.LinkPayrollRunReference;
            json["linklineItemID"] = line.LinkLineItemId;
        }
        if (line.ExitDate is { } exit)
            json["exitDate"] = IeFileText.Date(exit);
        return json;
    }

    /// <summary>The name NAERSA's file gives the pay frequency.</summary>
    public static string NaersaName(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Weekly => "Weekly",
        PayFrequency.Biweekly => "Fortnightly",
        PayFrequency.FourWeekly => "Four-Weekly",
        PayFrequency.Monthly => "Monthly",
        _ => "Other",
    };

    private static int? AepnNumberOf(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 9999 ? number : null;

    private static int FileNumberOf(string submissionId, string reference) =>
        submissionId.StartsWith(reference + "-", StringComparison.Ordinal)
        && int.TryParse(submissionId.AsSpan(reference.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : 0;
}
