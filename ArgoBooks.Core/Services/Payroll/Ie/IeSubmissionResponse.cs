using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

public enum IeResponseStopKind { Xml, Unreadable, OtherSubmission, Pending, NotReceived, Duplicate }

/// <summary>Why a response file can't be imported, with the submission ids for {0} and {1} where the sentence takes them.</summary>
public sealed record IeResponseStop(IeResponseStopKind Kind, IReadOnlyList<object> Args);

/// <summary>One error or warning from Revenue, with the employee whose payslip it is about when it names one.</summary>
public sealed record IeResponseEntry(IeSubmissionMessage Message, string? EmployeeId, string? Name);

/// <summary>What a ROS response file says about one submission, before it is stored.</summary>
public sealed record IeResponseRead(string RunId, string SubmissionId)
{
    public IeResponseStop? Stop { get; init; }

    public IeSubmissionStatus Status { get; init; }

    public IeSubmissionResponse? Response { get; init; }

    /// <summary>Payslips Revenue refused, each with its errors; an entry without an employee is about the whole submission.</summary>
    public IReadOnlyList<IeResponseEntry> Errors { get; init; } = [];

    public IReadOnlyList<IeResponseEntry> Warnings { get; init; } = [];
}

/// <summary>Imports the response file ROS downloads after Sign and Submit, read as Revenue's Check Payroll Submission response, and marks a file as sent without one (design 6.2).</summary>
public static class IeSubmissionResponseImporter
{
    public const string XmlSentence = "Choose the JSON response file ROS downloaded.";

    public const string UnreadableSentence = "Argo Books can't read this file. Choose the response file ROS downloaded after Sign and Submit.";

    /// <summary>{0} the submission id in the file, {1} the one being imported.</summary>
    public const string OtherSubmissionSentence = "This response is for submission {0}, not {1}. Choose the response for this submission.";

    public const string PendingSentence = "Revenue is still checking this submission. Download the response from ROS again once it shows as complete.";

    public const string NotReceivedSentence = "Revenue didn't receive this submission. Upload the file in ROS again.";

    /// <summary>{0} the submission id.</summary>
    public const string DuplicateSentence = "Revenue already has submission {0}. Import the response from the first time it was sent.";

    public const string FileReadySentence = "File ready";

    public const string SentNoResponseSentence = "Sent, response not imported";

    public const string CompletedSentence = "Accepted";

    public const string CompletedWithWarningsSentence = "Accepted with warnings";

    public const string CompletedWithErrorsSentence = "Some payslips refused";

    public const string DeletedSentence = "Deleted";

    /// <summary>Reads a response file for the submission the user is importing it against.</summary>
    /// <param name="importedAt">Now, in Irish time.</param>
    public static IeResponseRead Read(CompanyData data, IeSubmission submission, string text, DateTime importedAt)
    {
        var read = new IeResponseRead(submission.RunId, submission.SubmissionId);
        if (IeFileText.LooksLikeXml(text))
            return read with { Stop = new IeResponseStop(IeResponseStopKind.Xml, []) };

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text.TrimStart('\uFEFF'));
        }
        catch (JsonException)
        {
            return read with { Stop = new IeResponseStop(IeResponseStopKind.Unreadable, []) };
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return read with { Stop = new IeResponseStop(IeResponseStopKind.Unreadable, []) };
            if (IeFileText.Text(root, "submissionID") is { Length: > 0 } id && id != submission.SubmissionId)
                return read with { Stop = new IeResponseStop(IeResponseStopKind.OtherSubmission, [id, submission.SubmissionId]) };

            string? status = IeFileText.Text(root, "status")?.ToUpperInvariant();
            string? acknowledgement = IeFileText.Text(root, "acknowledgementStatus")?.ToUpperInvariant();
            if (status == null && acknowledgement == null)
                return read with { Stop = new IeResponseStop(IeResponseStopKind.Unreadable, []) };
            if (status == "NOT_ACKNOWLEDGED")
                return read with { Stop = new IeResponseStop(IeResponseStopKind.NotReceived, []) };
            if (status == "PENDING" || status == null && acknowledgement == "ACKNOWLEDGED")
                return read with { Stop = new IeResponseStop(IeResponseStopKind.Pending, []) };

            List<IeSubmissionMessage> errors = [.. Messages(IeFileText.Array(root, "validationErrors"), null)];
            List<IeSubmissionMessage> warnings = [.. Messages(IeFileText.Array(root, "validationWarnings"), null)];
            if (acknowledgement == "REJECTED")
            {
                if (errors.Any(e => e.Code == "2001"))
                    return read with { Stop = new IeResponseStop(IeResponseStopKind.Duplicate, [submission.SubmissionId]) };
                if (errors.Count == 0)
                    errors.Add(new IeSubmissionMessage { Code = "REJECTED" });
            }
            else if (status is not ("COMPLETED" or "PROCESSED"))
            {
                return read with { Stop = new IeResponseStop(IeResponseStopKind.Unreadable, []) };
            }

            int refused = 0;
            foreach (JsonElement invalid in IeFileText.Array(root, "invalidPayslips"))
            {
                refused++;
                errors.AddRange(Messages(IeFileText.Array(invalid, "errors"), IeFileText.Text(invalid, "lineItemID")));
            }
            foreach (JsonElement warned in IeFileText.Array(root, "payslipWarnings"))
                warnings.AddRange(Messages(IeFileText.Array(warned, "warnings"), IeFileText.Text(warned, "lineItemID")));

            JsonElement summary = IeFileText.Property(root, "submissionSummary") ?? default;
            int sent = (int)(Number(summary, "payslipCount") ?? submission.LineItemIds.Count);
            var response = new IeSubmissionResponse
            {
                ImportedAt = importedAt,
                Tax = Number(summary, "taxOnIncome") ?? 0m,
                Prsi = Number(summary, "prsi") ?? 0m,
                Usc = Number(summary, "usc") ?? 0m,
                Lpt = Number(summary, "lpt") ?? 0m,
                Payslips = acknowledgement == "REJECTED" ? 0 : Math.Max(0, sent - refused),
                Errors = errors,
                Warnings = warnings,
            };

            IeSubmissionStatus outcome = errors.Count > 0 ? IeSubmissionStatus.CompletedWithErrors
                : warnings.Count > 0 ? IeSubmissionStatus.CompletedWithWarnings
                : IeSubmissionStatus.Completed;
            return read with
            {
                Status = outcome,
                Response = response,
                Errors = [.. errors.Select(e => Entry(data, submission.RunId, e))],
                Warnings = [.. warnings.Select(w => Entry(data, submission.RunId, w))],
            };
        }
    }

    /// <summary>Stores the response against its submission: the status, Revenue's totals and each error and warning.</summary>
    /// <exception cref="ArgumentException">The read stopped, or its submission is no longer in the filing records.</exception>
    public static IeFilingChange Apply(CompanyData data, IeResponseRead read)
    {
        if (read.Stop != null || read.Response == null)
            throw new ArgumentException("The response can't be imported: " + read.Stop?.Kind, nameof(read));
        if (Find(data, read.RunId, read.SubmissionId) == null)
            throw new ArgumentException("The submission isn't in the filing records.", nameof(read));

        return IeFilingChange.Make(data, [], records =>
        {
            IeSubmission submission = Find(records, read.RunId, read.SubmissionId)!;
            submission.Status = read.Status;
            submission.SentAt ??= read.Response.ImportedAt;
            submission.Response = read.Response.Copy();
        }, records => Find(records, read.RunId, read.SubmissionId));
    }

    /// <summary>Marks a file as uploaded in ROS without importing a response: it counts towards the month and keeps asking for the response.</summary>
    /// <param name="sentAt">When it was sent, in Irish time.</param>
    /// <exception cref="ArgumentException">The submission is no longer in the filing records.</exception>
    public static IeFilingChange MarkSent(CompanyData data, IeSubmission submission, DateTime sentAt)
    {
        if (Find(data, submission.RunId, submission.SubmissionId) == null)
            throw new ArgumentException("The submission isn't in the filing records.", nameof(submission));

        return IeFilingChange.Make(data, [], records =>
        {
            IeSubmission live = Find(records, submission.RunId, submission.SubmissionId)!;
            live.SentAt ??= sentAt;
            if (live.Status == IeSubmissionStatus.FileReady)
                live.Status = IeSubmissionStatus.SentNoResponse;
        }, records => Find(records, submission.RunId, submission.SubmissionId));
    }

    /// <summary>The errors and warnings stored for a submission, with whose payslip each is about.</summary>
    public static IReadOnlyList<IeResponseEntry> Entries(CompanyData data, IeSubmission submission, bool warnings = false) =>
        [.. ((warnings ? submission.Response?.Warnings : submission.Response?.Errors) ?? []).Select(m => Entry(data, submission.RunId, m))];

    /// <summary>The run's lines Revenue refused in the latest response, which Correct sends again.</summary>
    public static IReadOnlyList<PayRunLine> Refused(CompanyData data, PayRun run)
    {
        HashSet<string> refused = RefusedIds(data, run.Id);
        return [.. run.Lines.Where(l => l.Ie?.LineItemId is { } id && refused.Contains(id))];
    }

    public static string Sentence(IeResponseStop stop) => stop.Kind switch
    {
        IeResponseStopKind.Xml => XmlSentence,
        IeResponseStopKind.Unreadable => UnreadableSentence,
        IeResponseStopKind.OtherSubmission => OtherSubmissionSentence,
        IeResponseStopKind.Pending => PendingSentence,
        IeResponseStopKind.NotReceived => NotReceivedSentence,
        IeResponseStopKind.Duplicate => DuplicateSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(stop)),
    };

    /// <summary>The status as the Revenue submissions window shows it.</summary>
    public static string Sentence(IeSubmissionStatus status) => status switch
    {
        IeSubmissionStatus.FileReady => FileReadySentence,
        IeSubmissionStatus.SentNoResponse => SentNoResponseSentence,
        IeSubmissionStatus.Completed => CompletedSentence,
        IeSubmissionStatus.CompletedWithWarnings => CompletedWithWarningsSentence,
        IeSubmissionStatus.CompletedWithErrors => CompletedWithErrorsSentence,
        IeSubmissionStatus.Deleted => DeletedSentence,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    /// <summary>The line item ids Revenue refused in the run's submissions; every one of the submission's ids when Revenue refused it whole.</summary>
    internal static HashSet<string> RefusedIds(CompanyData data, string runId)
    {
        var refused = new HashSet<string>(StringComparer.Ordinal);
        foreach (IeSubmission submission in (data.IePayrollFilings?.Submissions ?? []).Where(s => s.RunId == runId && s.Status == IeSubmissionStatus.CompletedWithErrors))
        {
            List<IeSubmissionMessage> errors = submission.Response?.Errors ?? [];
            if (errors.Any(e => e.LineItemId == null))
                refused.UnionWith(submission.LineItemIds);
            else
                refused.UnionWith(errors.Select(e => e.LineItemId!));
        }
        return refused;
    }

    private static IEnumerable<IeSubmissionMessage> Messages(IEnumerable<JsonElement> list, string? lineItemId) =>
        list.Select(m => new IeSubmissionMessage
        {
            LineItemId = lineItemId ?? (IeFileText.Text(m, "id") is { Length: > 0 } id ? id : null),
            Code = IeFileText.Text(m, "code") ?? string.Empty,
            Description = IeFileText.Text(m, "description") ?? string.Empty,
            Path = IeFileText.Text(m, "path") is { Length: > 0 } path ? path : null,
        });

    private static decimal? Number(JsonElement element, string name) => element.ValueKind == JsonValueKind.Object ? IeFileText.Number(element, name) : null;

    private static IeResponseEntry Entry(CompanyData data, string runId, IeSubmissionMessage message)
    {
        PayRunLine? line = message.LineItemId == null ? null
            : data.PayRuns.FirstOrDefault(r => r.Id == runId)?.Lines.FirstOrDefault(l => l.Ie?.LineItemId == message.LineItemId);
        Employee? employee = line == null ? null : data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        return new IeResponseEntry(message, line?.EmployeeId, employee != null ? IeRpnFiles.NameOf(employee) : line?.EmployeeName);
    }

    private static IeSubmission? Find(CompanyData data, string runId, string submissionId) =>
        data.IePayrollFilings is { } records ? Find(records, runId, submissionId) : null;

    private static IeSubmission? Find(IePayrollFilingRecords records, string runId, string submissionId) =>
        records.Submissions.FirstOrDefault(s => s.RunId == runId && s.SubmissionId == submissionId);
}
