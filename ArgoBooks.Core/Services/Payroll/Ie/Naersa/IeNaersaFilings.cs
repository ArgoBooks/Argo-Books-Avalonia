using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie.Naersa;

/// <summary>What sending a contribution file live did: NAERSA's answers, and the file marked as uploaded with the lines NAERSA refused left unsent, which undo takes back.</summary>
public sealed class IeNaersaContributionsSent
{
    private readonly IeMffUploaded _uploaded;
    private readonly IReadOnlyList<(IePayLine Line, IeMffUploaded.LineState Before)> _refused;

    internal IeNaersaContributionsSent(IeMffUploaded uploaded, IReadOnlyList<(IePayLine, IeMffUploaded.LineState)> refused, IReadOnlyList<string> refusedIds,
        string? acknowledgementNumber, bool wasDuplicate, IeNaersaReply<IeNaersaStatus>? status, IeNaersaReply<IeNaersaErrorDetails>? details, IeNaersaError? pollError)
    {
        _uploaded = uploaded;
        _refused = refused;
        RefusedLineItemIds = refusedIds;
        AcknowledgementNumber = acknowledgementNumber;
        WasDuplicate = wasDuplicate;
        Status = status;
        Details = details;
        PollError = pollError;
    }

    /// <summary>The file as the filing records log it.</summary>
    public IeMffFile Record => _uploaded.Record;

    /// <summary>Null when NAERSA already had the submission.</summary>
    public string? AcknowledgementNumber { get; }

    /// <summary>NAERSA already held this submission (MFFERR020), so an earlier send arrived and this one was checked instead.</summary>
    public bool WasDuplicate { get; }

    /// <summary>checkstatus's last answer; null when polling failed.</summary>
    public IeNaersaReply<IeNaersaStatus>? Status { get; }

    /// <summary>errordetails' answer, fetched when checkstatus reports errors or warnings.</summary>
    public IeNaersaReply<IeNaersaErrorDetails>? Details { get; }

    /// <summary>The lines NAERSA refused, which X1's next file for the run sends again.</summary>
    public IReadOnlyList<string> RefusedLineItemIds { get; }

    /// <summary>Why NAERSA's check couldn't be fetched; the file stays uploaded and <see cref="IeNaersaFilings.CheckContributionsAsync"/> asks again.</summary>
    public IeNaersaError? PollError { get; }

    public void Undo() => _uploaded.Undo();

    public void Redo()
    {
        _uploaded.Redo();
        foreach ((IePayLine line, IeMffUploaded.LineState before) in _refused)
            before.Set(line);
    }
}

/// <summary>A contribution file sent earlier, checked again: NAERSA's status and, when it reports any, its errors and warnings.</summary>
public sealed record IeNaersaContributionsChecked(IeNaersaReply<IeNaersaStatus> Status, IeNaersaReply<IeNaersaErrorDetails>? Details);

/// <summary>The live MyFutureFund route, which keeps the same records as the file route (design 7.5): NAERSA's AEPN read by X1's importer, X1's contribution file sent and marked as uploaded.</summary>
public static class IeNaersaFilings
{
    /// <summary>The name the AEPN import log shows for an AEPN fetched from NAERSA rather than from a file, with the batch after it when there are several.</summary>
    public const string SourceName = "NAERSA";

    /// <summary>Downloads every batch of the employer's AEPN and reads it with X1's importer, without applying it.</summary>
    /// <param name="irishNow">Now, in Irish time.</param>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused a call.</exception>
    public static async Task<IeAepnImportResult> GetAepnAsync(IeNaersaClient client, CompanyData data, DateTime irishNow, CancellationToken cancellationToken = default)
    {
        string employer = IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber);
        if (employer.Length == 0)
        {
            return new IeAepnImportResult([SourceName], irishNow)
            {
                Stop = new IeAepnImportStop(IeAepnImportStopKind.NoEmployerNumber, IeAepnImporter.NoEmployerNumberSentence, []),
            };
        }

        IReadOnlyList<IeNaersaReply<IeNaersaAepnBatch>> replies = await client.DownloadAepnAsync(employer, cancellationToken);
        bool several = replies[0].Value.MaxBatchNumber > 1;
        var files = new List<(string FileName, string Text)>();
        for (int i = 0; i < replies.Count; i++)
        {
            string name = several ? $"{SourceName}-{i + 1}" : SourceName;
            // An empty first batch is the whole AEPN, so the importer sees nobody on it; an empty later batch is left for the importer to report as missing.
            if (!replies[i].NoData)
                files.Add((name, replies[i].Body));
            else if (i == 0)
                files.Add((name, EmptyAepn(employer, replies[i].Messages)));
        }
        return IeAepnImporter.Read(data, files, irishNow);
    }

    /// <summary>Send to MyFutureFund: posts X1's file, marks it uploaded, polls checkstatus, and leaves the lines NAERSA refused unsent so the next file has them.</summary>
    /// <param name="irishNow">Gives now in Irish time.</param>
    /// <exception cref="ArgumentException">The file has problems, so nothing is sent.</exception>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the file itself; nothing is recorded.</exception>
    public static async Task<IeNaersaContributionsSent> SendContributionsAsync(IeNaersaClient client, CompanyData data, IeMffSubmission submission, Func<DateTime> irishNow,
        CancellationToken cancellationToken = default)
    {
        string? acknowledgement = null;
        bool duplicate = false;
        try
        {
            acknowledgement = (await client.SubmitContributionsAsync(submission, cancellationToken)).Value.AcknowledgementNumber;
        }
        catch (IeNaersaException e) when (e.Error.Has(IeNaersaCodes.DuplicateSubmission))
        {
            duplicate = true;
        }

        List<(string Id, IePayLine Line, IeMffUploaded.LineState Before)> sent =
        [
            .. submission.Lines.Select(l => (l.LineItemId, l.Line.Ie!, IeMffUploaded.LineState.Of(l.Line.Ie!))),
            .. submission.DeletedLines.Select(l => (l.Ie!.MffLineItemId ?? string.Empty, l.Ie!, IeMffUploaded.LineState.Of(l.Ie!))),
        ];
        IeMffUploaded uploaded = IeMyFutureFundFile.MarkUploaded(data, submission, irishNow());

        IeNaersaReply<IeNaersaStatus>? status = null;
        IeNaersaReply<IeNaersaErrorDetails>? details = null;
        IeNaersaError? pollError = null;
        try
        {
            status = await client.WaitForStatusAsync(submission.TaxYear, submission.EmployerRegistrationNumber, submission.PayrollRunReference, submission.SubmissionId,
                cancellationToken);
            if (status.Value.HasErrors || status.Value.HasWarnings)
            {
                details = await client.ErrorDetailsAsync(submission.TaxYear, submission.EmployerRegistrationNumber, submission.PayrollRunReference, submission.SubmissionId,
                    cancellationToken);
            }
        }
        catch (IeNaersaException e)
        {
            pollError = e.Error;
        }

        HashSet<string> refusedIds = status?.Value.Status == IeNaersaUploadStatus.Error
            ? [.. sent.Select(s => s.Id)]
            : [.. details?.Value.RecordErrors.Select(r => r.LineItemId).OfType<string>() ?? []];
        List<(string Id, IePayLine Line, IeMffUploaded.LineState Before)> refused = [.. sent.Where(s => refusedIds.Contains(s.Id))];
        foreach ((_, IePayLine line, IeMffUploaded.LineState before) in refused)
            before.Set(line);

        return new IeNaersaContributionsSent(uploaded, [.. refused.Select(r => (r.Line, r.Before))], [.. refused.Select(r => r.Id)],
            acknowledgement, duplicate, status, details, pollError);
    }

    /// <summary>Asks NAERSA again about a file sent earlier whose check never came; the records stay as they are.</summary>
    /// <exception cref="ArgumentException">The file's pay run isn't in the company.</exception>
    /// <exception cref="IeNaersaException">NAERSA couldn't be reached or refused the call.</exception>
    public static async Task<IeNaersaContributionsChecked> CheckContributionsAsync(IeNaersaClient client, CompanyData data, IeMffFile file, CancellationToken cancellationToken = default)
    {
        PayRun run = data.PayRuns.FirstOrDefault(r => r.Id == file.RunId)
                     ?? throw new ArgumentException("The file's pay run isn't in the company.", nameof(file));
        IePayLine first = run.Lines.Select(l => l.Ie).OfType<IePayLine>().FirstOrDefault()
                          ?? throw new ArgumentException("The file's pay run has no Irish pay lines.", nameof(file));
        string employer = IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber);

        IeNaersaReply<IeNaersaStatus> status = await client.WaitForStatusAsync(first.TaxYear, employer, first.PayrollRunReference, file.SubmissionId, cancellationToken);
        IeNaersaReply<IeNaersaErrorDetails>? details = status.Value.HasErrors || status.Value.HasWarnings
            ? await client.ErrorDetailsAsync(first.TaxYear, employer, first.PayrollRunReference, file.SubmissionId, cancellationToken)
            : null;
        return new IeNaersaContributionsChecked(status, details);
    }

    /// <summary>An AEPN download body with nobody on it, carrying NAERSA's messages so the importer notes them.</summary>
    private static string EmptyAepn(string employer, IReadOnlyList<IeNaersaMessage> messages) => new JsonObject
    {
        ["inputFields"] = new JsonObject { ["employerReg"] = employer },
        ["data"] = new JsonObject
        {
            ["requestType"] = "aepnResponse",
            ["totalCount"] = 0,
            ["batchNumber"] = 1,
            ["maxBatchNumber"] = 1,
            ["aepnResponseBody"] = new JsonObject { ["aepnDataset"] = new JsonArray() },
        },
        ["errors"] = new JsonObject
        {
            ["empty"] = messages.Count == 0,
            ["errorDetails"] = new JsonArray([.. messages.Select(m => (JsonNode)new JsonObject { ["errorCode"] = m.Code, ["message"] = m.Message })]),
        },
    }.ToJsonString();
}
