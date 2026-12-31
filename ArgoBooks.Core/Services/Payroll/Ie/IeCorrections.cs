using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What a correction puts right on one employee's payslip in a run; a field left null keeps what Revenue was told.</summary>
public sealed record IePayslipCorrection(string EmployeeId)
{
    public string? Ppsn { get; init; }

    public string? EmploymentId { get; init; }

    public DateTime? StartDate { get; init; }

    public DateTime? LeaveDate { get; init; }

    public IeDirector? Director { get; init; }

    /// <summary>The PRSI subclasses and insurable weeks the payslip should have reported.</summary>
    public IReadOnlyList<IePrsiClassWeeks>? PrsiWeeks { get; init; }
}

public enum IeCorrectionStopKind { NotApproved, NotSent, CorrectionWaiting, NothingToCorrect }

/// <summary>A correction file for a run, or why there is none.</summary>
public sealed record IeCorrectionResult(IePayrollSubmission? Submission, IeCorrectionStopKind? Stop);

/// <summary>The correction files that bring a year's payslips into line with an employee's PPSN, Employment ID and name: one per pay run, because Revenue's line item ids belong to their run.</summary>
public sealed record IeEmployeeCorrection(string EmployeeId, string Name)
{
    public IReadOnlyList<IePayrollSubmission> Files { get; init; } = [];

    /// <summary>Runs left out because a correction file of their own waits to be sent.</summary>
    public IReadOnlyList<string> WaitingRunIds { get; init; } = [];

    /// <summary>Whether a valid PPSN was replaced by another, which deletes the payslips and sends them again.</summary>
    public bool IsWrongPpsn => OldPpsn != null;

    public string? OldPpsn { get; init; }

    public string? NewPpsn { get; init; }

    /// <summary>The first and last pay dates of the payslips sent again under the new PPSN.</summary>
    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    /// <summary>The message for Revenue in MyEnquiries after a wrong PPSN, in English as Revenue reads it; null otherwise.</summary>
    public string? MyEnquiries { get; init; }
}

/// <summary>Corrections in a run's own payroll run reference, deletions for a void whose money never went out, a wrong PPSN and relinking unlinked payslips (design 6.3).</summary>
public static class IeCorrections
{
    public const string DeleteSentence = "Revenue asks you to amend rather than delete. Void only if the money never went out.";

    public const string NotApprovedSentence = "Only an approved pay run can be corrected.";

    public const string NotSentSentence = "This pay run's file hasn't been sent yet. Put the details right and download the file again instead.";

    public const string CorrectionWaitingSentence = "A correction file for this pay run is waiting. Send it to Revenue before making another.";

    public const string NothingToCorrectSentence = "These payslips already match what Revenue was told.";

    /// <summary>Sent to Revenue in English: {0} employer registration number, {1} name, {2} Employment ID, {3} wrong PPSN, {4} right PPSN, {5} and {6} the first and last pay dates.</summary>
    public const string MyEnquiriesMessage = "Employer registration number {0}. We reported payslips for {1}, Employment ID {2}, under PPSN {3} in error. Their correct PPSN is {4}. We have deleted the payslips with pay dates from {5} to {6} under PPSN {3} and sent them again under PPSN {4}. Please update their record.";

    /// <summary>A correction file for the run with the window's changes and every payslip Revenue refused, each replaced line under a new line item id.</summary>
    /// <param name="madeAt">When the file is made, in Irish time.</param>
    public static IeCorrectionResult Correct(CompanyData data, PayRun run, IEnumerable<IePayslipCorrection> corrections, DateTime madeAt, string softwareVersion)
    {
        if (!IePayrollService.Stands(run))
            return new IeCorrectionResult(null, IeCorrectionStopKind.NotApproved);
        if (IePayrollSubmissionFile.Original(data, run.Id) is not { Status: not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted) })
            return new IeCorrectionResult(null, IeCorrectionStopKind.NotSent);
        if (Waiting(data, run.Id) != null)
            return new IeCorrectionResult(null, IeCorrectionStopKind.CorrectionWaiting);

        Dictionary<string, IePayslipCorrection> byEmployee = [];
        foreach (IePayslipCorrection correction in corrections)
            byEmployee[correction.EmployeeId] = correction;

        IePayrollSubmission? submission = Build(data, run, (line, employee, reported) =>
        {
            if (!byEmployee.TryGetValue(line.EmployeeId, out IePayslipCorrection? c))
                return null;

            string ppsn = c.Ppsn != null ? IeIds.Normalize(c.Ppsn) : reported.Ppsn;
            string employmentId = c.EmploymentId?.Trim() ?? (reported.EmploymentId.Length > 0 ? reported.EmploymentId : employee?.Ie?.EmploymentId.Trim() ?? string.Empty);
            IeReportedDetails details = reported with
            {
                Ppsn = ppsn,
                EmploymentId = ppsn.Length > 0 ? employmentId : string.Empty,
                StartDate = c.StartDate?.Date ?? reported.StartDate,
                LeaveDate = c.LeaveDate?.Date ?? reported.LeaveDate,
                Director = c.Director ?? reported.Director,
                SendsDirector = c.Director is { } director ? director != IeDirector.NotDirector : reported.SendsDirector,
            };
            IReadOnlyList<IePrsiClassWeeks>? weeks = c.PrsiWeeks is { Count: > 0 } given && !given.SequenceEqual(IePayrollSubmissionFile.ClassWeeks(line.Ie!.Prsi)) ? given : null;
            return details == reported && weeks == null ? null : new Target(details, weeks);
        }, resendRefused: true, madeAt, softwareVersion);

        return submission == null ? new IeCorrectionResult(null, IeCorrectionStopKind.NothingToCorrect) : new IeCorrectionResult(submission, null);
    }

    /// <summary>The files that bring the tax year's sent payslips into line with the employee's PPSN, Employment ID and name: a wrong PPSN deletes and sends again, a PPSN given later amends so the employer reference and name match.</summary>
    public static IeEmployeeCorrection ForEmployee(CompanyData data, string employeeId, int taxYear, DateTime madeAt, string softwareVersion)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == employeeId);
        if (employee?.Ie is not { } ie)
            return new IeEmployeeCorrection(employeeId, employee?.Name ?? string.Empty);

        string ppsn = IeIds.Normalize(ie.Ppsn);
        string employmentId = ie.EmploymentId.Trim();
        string first = IeFileText.PlainName(ie.FirstName);
        string family = IeFileText.PlainName(ie.FamilyName);
        var files = new List<IePayrollSubmission>();
        var waiting = new List<string>();
        var moved = new List<DateTime>();
        string? oldPpsn = null;

        foreach (PayRun run in data.PayRuns
                     .Where(r => IePayrollService.Stands(r) && r.Lines.Any(l => l.EmployeeId == employeeId && l.Ie?.TaxYear == taxYear))
                     .OrderBy(r => r.PayDate)
                     .ThenBy(r => r.ApprovedAt ?? r.CreatedAt))
        {
            if (IePayrollSubmissionFile.Original(data, run.Id) is not { Status: not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted) })
                continue;
            if (Waiting(data, run.Id) != null)
            {
                waiting.Add(run.Id);
                continue;
            }

            IePayrollSubmission? file = Build(data, run, (line, _, reported) =>
            {
                if (line.EmployeeId != employeeId)
                    return null;

                bool relink = reported.Ppsn.Length == 0 && ppsn.Length > 0;
                IeReportedDetails details = relink
                    ? reported with { Ppsn = ppsn, EmploymentId = employmentId }
                    : reported with { Ppsn = ppsn, EmploymentId = ppsn.Length > 0 ? employmentId : string.Empty, FirstName = first, FamilyName = family };
                if (details == reported)
                    return null;
                if (IeIds.IsPpsn(reported.Ppsn) && IeIds.IsPpsn(ppsn) && reported.Ppsn != ppsn)
                {
                    oldPpsn ??= reported.Ppsn;
                    moved.Add(run.PayDate.Date);
                }
                return new Target(details, null);
            }, resendRefused: false, madeAt, softwareVersion);

            if (file != null)
                files.Add(file);
        }

        string name = IeRpnFiles.NameOf(employee);
        string? message = oldPpsn == null ? null : string.Format(CultureInfo.InvariantCulture, MyEnquiriesMessage,
            IeIds.Normalize(data.Settings.Company.IePayroll?.EmployerRegistrationNumber), name, employmentId, oldPpsn, ppsn,
            moved.Min().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), moved.Max().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));

        return new IeEmployeeCorrection(employeeId, name)
        {
            Files = files,
            WaitingRunIds = waiting,
            OldPpsn = oldPpsn,
            NewPpsn = oldPpsn == null ? null : ppsn,
            From = oldPpsn == null ? null : moved.Min(),
            To = oldPpsn == null ? null : moved.Max(),
            MyEnquiries = message,
        };
    }

    /// <summary>The file deleting a voided run's payslips Revenue holds, to send the same day; null when nothing of the run reached Revenue.</summary>
    /// <param name="run">The voided run or the reversal that voids it.</param>
    public static IePayrollSubmission? ForVoid(CompanyData data, PayRun run, DateTime madeAt, string softwareVersion)
    {
        if (Voided(data, run) is not { } original)
            return null;

        HashSet<string> accepted = IeRpnFiles.AcceptedLineItemIds(data);
        HashSet<string> deleted = SentDeletions(data, original.Id);
        List<string> ids = [.. original.Lines.Select(l => l.Ie).OfType<IePayLine>().Select(ie => Standing(ie, accepted, deleted)).OfType<string>().Distinct()];
        if (ids.Count == 0)
            return null;

        string reference = IePayrollSubmissionFile.ReferenceOf(original.Lines.First(l => l.Ie != null).Ie!);
        return IePayrollSubmissionFile.Empty(data, original, reference, NextCount(data, original.Id, reference), IeSubmissionKind.Deletion, madeAt, softwareVersion)
            with { LineItemIdsToDelete = ids };
    }

    /// <summary>Marks a voided run's files that were never sent as Deleted, so nobody sends them, leaving its deletion file to send; null when there are none.</summary>
    /// <param name="run">The voided run or the reversal that voids it.</param>
    public static IeFilingChange? WithdrawUnsent(CompanyData data, PayRun run)
    {
        if (Voided(data, run) is not { } original || data.IePayrollFilings?.Submissions.Any(s => Unsent(s, original.Id)) != true)
            return null;

        return IeFilingChange.Make(data, [], records =>
        {
            foreach (IeSubmission submission in records.Submissions.Where(s => Unsent(s, original.Id)))
                submission.Status = IeSubmissionStatus.Deleted;
        });
    }

    /// <summary>The run's correction or deletion file not yet sent, which the window offers to download instead of Correct.</summary>
    public static IeSubmission? Waiting(CompanyData data, string runId) =>
        data.IePayrollFilings?.Submissions.FirstOrDefault(s => s.RunId == runId && s.Kind != IeSubmissionKind.Original && s.Status == IeSubmissionStatus.FileReady);

    /// <summary>The line item id Revenue holds for a pay: its own once sent and not refused, else the one a waiting or refused correction replaces; null when Revenue holds none.</summary>
    internal static string? Standing(IePayLine line, HashSet<string> accepted, HashSet<string> deleted)
    {
        if (line.LineItemId is { } id && accepted.Contains(id) && !deleted.Contains(id))
            return id;
        return line.PreviousLineItemId is { } previous && accepted.Contains(previous) && !deleted.Contains(previous) ? previous : null;
    }

    /// <summary>The line item ids the run's sent submissions asked Revenue to delete.</summary>
    internal static HashSet<string> SentDeletions(CompanyData data, string runId) =>
    [
        .. (data.IePayrollFilings?.Submissions ?? [])
            .Where(s => s.RunId == runId && s.Status is not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted)
                        && !(s.Status == IeSubmissionStatus.CompletedWithErrors && s.Response?.Errors.Any(e => e.LineItemId == null) == true))
            .SelectMany(s => s.LineItemIdsToDelete),
    ];

    private sealed record Target(IeReportedDetails Details, IReadOnlyList<IePrsiClassWeeks>? Weeks);

    private static IePayrollSubmission? Build(CompanyData data, PayRun run, Func<PayRunLine, Employee?, IeReportedDetails, Target?> target, bool resendRefused,
        DateTime madeAt, string softwareVersion)
    {
        List<PayRunLine> lines = [.. run.Lines.Where(l => l.Ie != null)];
        if (lines.Count == 0)
            return null;

        HashSet<string> accepted = IeRpnFiles.AcceptedLineItemIds(data);
        HashSet<string> deleted = SentDeletions(data, run.Id);
        HashSet<string> refused = IeSubmissionResponseImporter.RefusedIds(data, run.Id);
        string reference = IePayrollSubmissionFile.ReferenceOf(lines[0].Ie!);
        int count = NextCount(data, run.Id, reference);
        var payslips = new List<IePayslip>();
        var deletes = new List<string>();
        var changed = new List<string>();

        foreach (PayRunLine line in lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            IeReportedDetails reported = line.Ie!.Reported ?? IePayrollSubmissionFile.Fresh(data, run, line, employee);
            string? standing = Standing(line.Ie, accepted, deleted);
            bool resend = resendRefused && (standing == null || line.Ie.LineItemId is { } id && refused.Contains(id));
            Target? change = target(line, employee, reported);
            if (change == null && !resend)
                continue;

            IeReportedDetails details = change?.Details ?? reported;
            string lineItemId = IePayrollSubmissionFile.LineItemIdFor(reference, details, count);
            IePayslip payslip;
            if (standing == null)
            {
                payslip = IePayrollSubmissionFile.Payslip(data, run, line, employee, details, lineItemId, correctedWeeks: change?.Weeks);
            }
            else if (IeIds.IsPpsn(reported.Ppsn) && IeIds.IsPpsn(details.Ppsn) && reported.Ppsn != details.Ppsn)
            {
                // Revenue moves pay to another PPSN only by deleting the payslip and sending it again, never by amending it.
                deletes.Add(standing);
                payslip = IePayrollSubmissionFile.Payslip(data, run, line, employee, details, lineItemId, replaces: standing, correctedWeeks: change?.Weeks);
            }
            else
            {
                payslip = IePayrollSubmissionFile.Payslip(data, run, line, employee, details, lineItemId, previous: standing, replaces: standing, correctedWeeks: change?.Weeks);
            }

            payslips.Add(payslip);
            if (details.Ppsn != reported.Ppsn || details.EmploymentId != reported.EmploymentId || details.FirstName != reported.FirstName || details.FamilyName != reported.FamilyName)
                changed.Add(line.EmployeeId);
        }

        if (payslips.Count == 0)
            return null;

        return IePayrollSubmissionFile.Empty(data, run, reference, count, IeSubmissionKind.Correction, madeAt, softwareVersion) with
        {
            Payslips = payslips,
            LineItemIdsToDelete = deletes,
            IdentityChanged = [.. changed.Distinct()],
        };
    }

    private static bool Unsent(IeSubmission submission, string runId) =>
        submission.RunId == runId && submission.Status == IeSubmissionStatus.FileReady && submission.Kind != IeSubmissionKind.Deletion;

    private static PayRun? Voided(CompanyData data, PayRun run)
    {
        PayRun? original = run.VoidsPayRunId is { Length: > 0 } voided ? data.PayRuns.FirstOrDefault(r => r.Id == voided) : run;
        return original is { Status: PayRunStatus.Void } && original.Lines.Any(l => l.Ie != null) ? original : null;
    }

    private static int NextCount(CompanyData data, string runId, string reference) =>
        1 + (data.IePayrollFilings?.Submissions ?? [])
            .Where(s => s.RunId == runId)
            .Select(s => CountOf(s.SubmissionId, reference))
            .DefaultIfEmpty(0)
            .Max();

    private static int CountOf(string submissionId, string reference) =>
        submissionId.StartsWith(reference + "-", StringComparison.Ordinal)
        && int.TryParse(submissionId.AsSpan(reference.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 0;
}
