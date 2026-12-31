using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie.Ros;

/// <summary>What sending a payroll submission live did: the record changes for the undo stack, and Revenue's answer read as the upload route reads it.</summary>
/// <param name="Read">The checked answer; null when polling failed, and a Pending stop when Revenue hadn't finished by the last poll.</param>
/// <param name="PollError">Why the answer couldn't be fetched; the submission stays "Sent, response not imported".</param>
public sealed record IeRosPayrollSent(IReadOnlyList<IeFilingChange> Changes, IeResponseRead? Read, string? AcknowledgementId, IeRosError? PollError);

/// <summary>A sent submission checked again: Revenue's answer, and the change that stored it when it was complete.</summary>
public sealed record IeRosPayrollChecked(IeFilingChange? Change, IeResponseRead Read);

/// <summary>What sending an Enhanced Reporting file live did; nothing is recorded when Revenue rejects it.</summary>
/// <param name="Check">Revenue's check of the file; null when it was rejected or polling failed.</param>
public sealed record IeRosErrSent(IReadOnlyList<IeFilingChange> Changes, IeRosAcknowledgement Acknowledgement, IeRosReply<IeCheckErrSubmissionResponse>? CheckReply, IeRosError? PollError)
{
    public IeCheckErrSubmissionResponse? Check => CheckReply?.Value;
}

/// <summary>The live route's sends, which keep the same filing records the upload route keeps (design 6.6): X2's files are posted, their answers imported by X2's importer, and X1's RPN answers read by X1's.</summary>
public static class IeRosFilings
{
    /// <summary>The name the RPN import log shows for RPNs fetched from ROS rather than from a file.</summary>
    public const string SourceName = "ROS";

    /// <summary>Gets RPNs from ROS: Look up RPN for the existing employees, then New RPN for each file of new ones, each answer read but not yet applied.</summary>
    /// <param name="irishNow">Now, in Irish time.</param>
    /// <exception cref="ArgumentException">A problem from <see cref="IeRpnFiles.Problems"/> stops a request.</exception>
    public static async Task<IReadOnlyList<IeRpnImportResult>> GetRpnsAsync(IeRosClient client, CompanyData data, IeRpnRequest request, DateTime irishNow,
        CancellationToken cancellationToken = default)
    {
        var results = new List<IeRpnImportResult>();
        if (request.Existing.Count > 0)
        {
            IeRosReply<IeLookupRpnResponse> lookup = await client.LookUpRpnsAsync(request, cancellationToken);
            results.Add(IeRpnImporter.Read(data, SourceName, lookup.Body, request.TaxYear, irishNow));
        }
        for (int file = 1; file <= IeRpnFiles.NewFileCount(request); file++)
        {
            IeRosReply<IeNewRpnResponse> added = await client.NewRpnAsync(request, file, cancellationToken);
            results.Add(IeRpnImporter.Read(data, SourceName, added.Body, request.TaxYear, irishNow));
        }
        return results;
    }

    /// <summary>Send to Revenue: posts the submission, records it, and polls Check Payroll Submission until Revenue has finished, storing its answer.</summary>
    /// <param name="irishNow">Gives now in Irish time, asked afresh at each step.</param>
    /// <exception cref="IeRosException">Revenue couldn't be reached or refused the call itself; nothing is recorded.</exception>
    /// <exception cref="ArgumentException">The submission has problems.</exception>
    public static async Task<IeRosPayrollSent> SendPayrollAsync(IeRosClient client, CompanyData data, IePayrollSubmission file, Func<DateTime> irishNow,
        CancellationToken cancellationToken = default)
    {
        IeRosReply<IeRosAcknowledgement> reply = await Acknowledged(() => client.SubmitPayrollAsync(file, cancellationToken));

        var changes = new List<IeFilingChange>();
        IeFilingChange recorded = IePayrollSubmissionFile.Record(data, file);
        changes.Add(recorded);
        IeSubmission submission = recorded.Submission!;

        if (!reply.Value.IsAcknowledged && !reply.Value.IsDuplicate)
        {
            IeResponseRead rejected = IeSubmissionResponseImporter.Read(data, submission, reply.Body, irishNow());
            if (rejected.Stop == null)
                changes.Add(IeSubmissionResponseImporter.Apply(data, rejected));
            return new IeRosPayrollSent(changes, rejected, reply.Value.AcknowledgementId, null);
        }

        changes.Add(IeSubmissionResponseImporter.MarkSent(data, submission, irishNow()));
        try
        {
            IeRosReply<IeCheckPayrollSubmissionResponse> check = await client.WaitForPayrollSubmissionAsync(
                file.EmployerRegistrationNumber, file.TaxYear, file.PayrollRunReference, file.SubmissionId, cancellationToken);
            (IeFilingChange? stored, IeResponseRead read) = Import(data, submission, check.Body, irishNow());
            if (stored != null)
                changes.Add(stored);
            return new IeRosPayrollSent(changes, read, reply.Value.AcknowledgementId, null);
        }
        catch (IeRosException e)
        {
            return new IeRosPayrollSent(changes, null, reply.Value.AcknowledgementId, e.Error);
        }
    }

    /// <summary>Fetches Revenue's answer for a submission sent earlier whose answer never came, and stores it once Revenue has finished.</summary>
    /// <exception cref="IeRosException">Revenue couldn't be reached or refused the call.</exception>
    /// <exception cref="ArgumentException">The submission's pay run isn't in the company.</exception>
    public static async Task<IeRosPayrollChecked> CheckPayrollAsync(IeRosClient client, CompanyData data, IeSubmission submission, Func<DateTime> irishNow,
        CancellationToken cancellationToken = default)
    {
        PayRun run = data.PayRuns.FirstOrDefault(r => r.Id == submission.RunId)
                     ?? throw new ArgumentException("The submission's pay run isn't in the company.", nameof(submission));
        int taxYear = run.Lines.Select(l => l.Ie?.TaxYear).FirstOrDefault(y => y is > 0) ?? run.PayDate.Year;
        string employer = IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber);

        IeRosReply<IeCheckPayrollSubmissionResponse> check = await client.WaitForPayrollSubmissionAsync(
            employer, taxYear, submission.RunReference, submission.SubmissionId, cancellationToken);
        (IeFilingChange? stored, IeResponseRead read) = Import(data, submission, check.Body, irishNow());
        return new IeRosPayrollChecked(stored, read);
    }

    /// <summary>Posts an Enhanced Reporting file; once Revenue acknowledges it, records it as sent and polls its check.</summary>
    /// <exception cref="IeRosException">Revenue couldn't be reached or refused the call itself; nothing is recorded.</exception>
    /// <exception cref="ArgumentException">The file has problems.</exception>
    public static async Task<IeRosErrSent> SendEnhancedReportingAsync(IeRosClient client, CompanyData data, IeErrSubmission file, Func<DateTime> irishNow,
        CancellationToken cancellationToken = default)
    {
        IeRosReply<IeRosAcknowledgement> reply = await Acknowledged(() => client.SubmitEnhancedReportingAsync(file, cancellationToken));
        if (!reply.Value.IsAcknowledged && !reply.Value.IsDuplicate)
            return new IeRosErrSent([], reply.Value, null, null);

        List<IeFilingChange> changes =
        [
            IeEnhancedReportingFile.Record(data, file),
            IeEnhancedReportingFile.MarkSent(data, file.SubmissionId, irishNow()),
        ];
        try
        {
            IeRosReply<IeCheckErrSubmissionResponse> check = await client.WaitForEnhancedReportingSubmissionAsync(
                file.EmployerRegistrationNumber, file.TaxYear, file.RunReference, file.SubmissionId, cancellationToken);
            return new IeRosErrSent(changes, reply.Value, check, null);
        }
        catch (IeRosException e)
        {
            return new IeRosErrSent(changes, reply.Value, null, e.Error);
        }
    }

    /// <summary>Reads a check answer with X2's importer and stores it unless Revenue is still working on it.</summary>
    private static (IeFilingChange? Stored, IeResponseRead Read) Import(CompanyData data, IeSubmission submission, string body, DateTime now)
    {
        IeResponseRead read = IeSubmissionResponseImporter.Read(data, submission, body, now);
        return (read.Stop == null ? IeSubmissionResponseImporter.Apply(data, read) : null, read);
    }

    /// <summary>The submission's answer, including a rejection Revenue sends with a 400 status, as its duplicate-submission example does.</summary>
    private static async Task<IeRosReply<IeRosAcknowledgement>> Acknowledged(Func<Task<IeRosReply<IeRosAcknowledgement>>> send)
    {
        try
        {
            return await send();
        }
        catch (IeRosException e) when (e.Error.Kind == IeRosErrorKind.BadRequest && Rejection(e.Error.Body) is { } rejected)
        {
            return new IeRosReply<IeRosAcknowledgement>(rejected, e.Error.Body);
        }
    }

    private static IeRosAcknowledgement? Rejection(string body)
    {
        try
        {
            IeRosAcknowledgement? answer = JsonSerializer.Deserialize<IeRosAcknowledgement>(body, IeRosClient.ReadOptions);
            return answer is { AcknowledgementStatus.Length: > 0 } ? answer : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
