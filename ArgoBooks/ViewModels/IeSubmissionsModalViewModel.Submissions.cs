using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class IeSubmissionsModalViewModel
{
    /// <summary>The most lines of a file the preview shows.</summary>
    public const int PreviewLines = 14;

    public ObservableCollection<IeSubmissionRow> Rows { get; } = [];

    public bool HasNoRows => Rows.Count == 0;

    [ObservableProperty]
    private string _previewTitle = string.Empty;

    /// <summary>The start of the newest file ready to send, line by line.</summary>
    public ObservableCollection<string> Preview { get; } = [];

    public bool HasPreview => Preview.Count > 0;

    [ObservableProperty]
    private bool _isPreviewOpen;

    /// <summary>Employees whose PPSN, Employment ID or name changed after Revenue had their payslips.</summary>
    public ObservableCollection<IeEmployeeCorrectionCard> EmployeeCorrections { get; } = [];

    public bool HasEmployeeCorrections => EmployeeCorrections.Count > 0;

    /// <summary>The message for Revenue's MyEnquiries after payslips moved to a corrected PPSN, in English as Revenue reads it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMyEnquiries))]
    private string _myEnquiries = string.Empty;

    public bool HasMyEnquiries => MyEnquiries.Length > 0;

    [RelayCommand]
    private void TogglePreview() => IsPreviewOpen = !IsPreviewOpen;

    private void RefreshSubmissions(CompanyData data)
    {
        Rows.Clear();
        Preview.Clear();
        PreviewTitle = string.Empty;
        EmployeeCorrections.Clear();

        int year = SelectedYear;
        var rows = new List<IeSubmissionRow>();
        (PayRun Run, IePayrollSubmission File)? preview = null;
        bool totalsShown = false;

        IEnumerable<PayRun> runs = data.PayRuns
            .Where(r => r.PayDate.Year == year && string.IsNullOrEmpty(r.VoidsPayRunId) && r.Status is PayRunStatus.Approved or PayRunStatus.Void
                        && r.Lines.Any(l => l.Ie != null))
            .OrderByDescending(r => r.PayDate)
            .ThenBy(r => FrequencyOrder(IePayLineInfo.Of(r).Frequency))
            .ThenByDescending(r => IePayLineInfo.Of(r).Sequence);
        foreach (PayRun run in runs)
        {
            IePayrollSubmission? ready = null;
            IeSubmissionRow? row = run.Status == PayRunStatus.Void ? VoidRow(data, run) : RunRow(data, run, !totalsShown, out ready);
            if (row == null)
                continue;
            totalsShown |= row.IsAccepted;
            rows.Add(row);
            // The preview shows the oldest file waiting, as it is the first one to send.
            if (ready != null)
                preview = (run, ready);
        }

        if ((_services.RatesFor(new DateTime(year, 12, 31)) ?? _services.RatesFor(new DateTime(year, 1, 1))) is { } rates)
            rows.AddRange(IeEnhancedReportingFile.Periods(data, year, rates, Now).Select(p => ErrRow(data, p, rates)).OfType<IeSubmissionRow>());

        foreach (IeSubmissionRow row in rows.OrderByDescending(r => r.SortDate))
            Rows.Add(row);

        if (preview is { } shown)
        {
            PreviewTitle = "Preview the {0} file".TranslateFormat(IeFilingText.ShortRun(shown.Run));
            string[] lines = IePayrollSubmissionFile.Write(shown.File).Replace("\r\n", "\n").Split('\n');
            foreach (string line in lines.Take(PreviewLines))
                Preview.Add(line);
            if (lines.Length > PreviewLines)
                Preview.Add("...");
        }

        foreach (Employee employee in data.Employees.Where(e => e.Ie != null))
        {
            IeEmployeeCorrection correction = IeCorrections.ForEmployee(data, employee.Id, year, Now, IeFilingServices.Version);
            if (correction.Files.Count > 0)
                EmployeeCorrections.Add(Card(correction));
        }

        OnPropertyChanged(nameof(HasNoRows));
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(HasEmployeeCorrections));
    }

    private static int FrequencyOrder(PayFrequency frequency) => frequency switch
    {
        PayFrequency.Monthly => 0,
        PayFrequency.FourWeekly => 1,
        PayFrequency.Biweekly => 2,
        _ => 3,
    };

    /// <param name="ready">The run's original file when it can be downloaded with nothing stopping it, for the preview.</param>
    private IeSubmissionRow? RunRow(CompanyData data, PayRun run, bool withTotals, out IePayrollSubmission? ready)
    {
        ready = null;
        IReadOnlyList<IeSubmission> all = IePayrollSubmissionFile.SubmissionsFor(data, run.Id);
        IeSubmission? original = all.FirstOrDefault(s => s.Kind == IeSubmissionKind.Original);

        if (IeCorrections.Waiting(data, run.Id) is { } waiting)
        {
            bool cached = _madeThisSession.ContainsKey(waiting.SubmissionId);
            return Row(run, IeSubmissionRowKind.Correction, "Correction ready · send today".Translate(), waiting) with
            {
                IsReady = true,
                CanDownload = cached,
                CanImport = true,
                CanMarkSent = true,
                Messages = cached ? [] : ["Send the correction file saved when it was made.".Translate()],
            };
        }

        if (all.LastOrDefault(s => s.Status == IeSubmissionStatus.SentNoResponse) is { } unanswered)
            return Row(run, IeSubmissionRowKind.Run, SentText(unanswered), unanswered) with { CanImport = true };

        if (original == null || original.Status == IeSubmissionStatus.FileReady)
        {
            if (IePayrollSubmissionFile.For(data, run, Now, IeFilingServices.Version) is not { } file)
                return null;
            List<string> problems = [.. IePayrollSubmissionFile.Problems(file).Select(p => IeFilingText.Sentence(IePayrollSubmissionFile.Sentence(p), p.Args))];
            if (problems.Count > 0)
                return Row(run, IeSubmissionRowKind.Run, "Put these right before sending the file:".Translate(), original) with { Messages = problems };

            ready = file;
            return Row(run, IeSubmissionRowKind.Run, "File ready · send by {0}".TranslateFormat(PayrollDateText.DayMonth(run.PayDate)), original) with
            {
                IsReady = true,
                CanDownload = true,
                CanImport = true,
                CanMarkSent = original != null,
            };
        }

        if (all.LastOrDefault(s => s.Response != null && s.Status != IeSubmissionStatus.Deleted) is not { Response: { } response } answered)
            return Row(run, IeSubmissionRowKind.Run, IeSubmissionResponseImporter.Sentence(original.Status).Translate(), original);

        string on = IeEmployeeText.CardDate(answered.SentAt ?? response.ImportedAt);
        if (answered.Status == IeSubmissionStatus.CompletedWithErrors)
        {
            return Row(run, IeSubmissionRowKind.Run, "Some payslips refused on {0}".TranslateFormat(on), answered) with
            {
                CanCorrect = true,
                Messages = Messages(data, answered, warnings: false),
            };
        }

        var parts = new List<string>
        {
            answered.Status == IeSubmissionStatus.CompletedWithWarnings ? "Accepted {0} with warnings".TranslateFormat(on) : "Accepted {0}".TranslateFormat(on),
        };
        if (withTotals)
        {
            parts.Add("tax {0}".TranslateFormat(IeEmployeeText.Amount(response.Tax)));
            parts.Add("USC {0}".TranslateFormat(IeEmployeeText.Amount(response.Usc)));
            parts.Add("PRSI {0}".TranslateFormat(IeEmployeeText.Amount(response.Prsi)));
            if (response.Lpt != 0m)
                parts.Add("LPT {0}".TranslateFormat(IeEmployeeText.Amount(response.Lpt)));
        }

        return Row(run, IeSubmissionRowKind.Run, string.Join(" · ", parts), answered) with
        {
            IsAccepted = true,
            Messages = Messages(data, answered, warnings: true),
        };
    }

    /// <summary>A voided run that reached Revenue: the file deleting its payslips, then where that file got to.</summary>
    private IeSubmissionRow? VoidRow(CompanyData data, PayRun run)
    {
        IReadOnlyList<IeSubmission> all = IePayrollSubmissionFile.SubmissionsFor(data, run.Id);
        IeSubmission? waiting = IeCorrections.Waiting(data, run.Id);
        if (IeCorrections.ForVoid(data, run, Now, IeFilingServices.Version) is { } deletion)
        {
            List<string> problems = [.. IePayrollSubmissionFile.Problems(deletion).Select(p => IeFilingText.Sentence(IePayrollSubmissionFile.Sentence(p), p.Args))];
            return Row(run, IeSubmissionRowKind.Deletion, "Deletion ready · send today".Translate(), waiting) with
            {
                IsReady = problems.Count == 0,
                CanDownload = problems.Count == 0,
                CanImport = problems.Count == 0,
                CanMarkSent = waiting != null && problems.Count == 0,
                Messages = problems,
            };
        }

        if (all.LastOrDefault(s => s.Kind == IeSubmissionKind.Deletion && s.Status == IeSubmissionStatus.SentNoResponse) is { } unanswered)
            return Row(run, IeSubmissionRowKind.Deletion, SentText(unanswered), unanswered) with { CanImport = true };

        if (all.LastOrDefault(s => s.Kind == IeSubmissionKind.Deletion && s.Response != null) is { Response: { } response } answered)
        {
            string on = IeEmployeeText.CardDate(answered.SentAt ?? response.ImportedAt);
            return answered.Status == IeSubmissionStatus.CompletedWithErrors
                ? Row(run, IeSubmissionRowKind.Deletion, "Some payslips refused on {0}".TranslateFormat(on), answered) with { Messages = Messages(data, answered, warnings: false) }
                : Row(run, IeSubmissionRowKind.Deletion, "Payslips deleted {0}".TranslateFormat(on), answered) with { IsAccepted = true };
        }

        return null;
    }

    private IeSubmissionRow? ErrRow(CompanyData data, IeErrPeriod period, IePayrollRateTable rates)
    {
        DateTime day = period.PaymentDate ?? period.Month!.Value;
        string label = IeEnhancedReportingFile.LabelSentence.TranslateFormat(period.PaymentDate is { } date
            ? IeEmployeeText.CardDate(date)
            : PayrollDateText.MonthYear(day));
        IeErrSubmission? file = period.HasChanges ? IeEnhancedReportingFile.For(data, day, rates, Now, IeFilingServices.Version) : null;
        int items = file?.Items.Count ?? period.LastFile?.Items.Count ?? 0;
        var row = new IeSubmissionRow
        {
            Kind = IeSubmissionRowKind.EnhancedReporting,
            PayDate = period.PaymentDate is { } paid ? IeEmployeeText.CardDate(paid) : PayrollDateText.ShortMonthYear(day),
            Run = label,
            Payslips = items.ToString(CultureInfo.InvariantCulture),
            Status = string.Empty,
            Key = period.RunReference,
            ErrPeriod = period,
            IsHighlighted = _highlight == period.RunReference,
            SortDate = period.PaymentDate ?? day.AddMonths(1).AddDays(-1),
        };

        bool unsent = period.LastFile is { SentAt: null };
        if (file != null)
        {
            List<string> problems = [.. IeEnhancedReportingFile.Problems(file).Select(p => IeFilingText.Sentence(IeEnhancedReportingFile.Sentence(p), p.Args))];
            return problems.Count > 0
                ? row with { Status = "Put these right before sending the file:".Translate(), Messages = problems }
                : row with
                {
                    Status = "File ready · send by {0}".TranslateFormat(PayrollDateText.DayMonth(period.DueBy)),
                    IsReady = true,
                    CanDownload = true,
                    CanMarkSent = unsent,
                };
        }

        if (unsent)
            return row with { Status = "File ready · send by {0}".TranslateFormat(PayrollDateText.DayMonth(period.DueBy)), IsReady = true, CanMarkSent = true };
        return period.LastFile is { SentAt: { } sent }
            ? row with { Status = "Sent {0}".TranslateFormat(IeEmployeeText.CardDate(sent)), IsAccepted = true }
            : null;
    }

    private IeSubmissionRow Row(PayRun run, IeSubmissionRowKind kind, string status, IeSubmission? submission) => new()
    {
        Kind = kind,
        PayDate = IeEmployeeText.CardDate(run.PayDate),
        Run = run.Status == PayRunStatus.Void ? "{0}, voided".TranslateFormat(PayRunDisplayItem.IeRunText(run)) : PayRunDisplayItem.IeRunText(run),
        Payslips = run.Lines.Count(l => l.Ie != null).ToString(CultureInfo.InvariantCulture),
        Status = status,
        Key = run.Id,
        PayRun = run,
        Submission = submission,
        IsHighlighted = _highlight == run.Id,
        SortDate = run.PayDate.Date,
    };

    private static string SentText(IeSubmission submission) =>
        "Sent {0}, response not imported".TranslateFormat(IeEmployeeText.CardDate(submission.SentAt ?? submission.MadeAt));

    private static List<string> Messages(CompanyData data, IeSubmission submission, bool warnings) =>
    [
        .. IeSubmissionResponseImporter.Entries(data, submission, warnings).Select(e => e.Name is { Length: > 0 } name
            ? "{0}: {1} ({2})".TranslateFormat(name, e.Message.Description, e.Message.Code)
            : "{0} ({1})".TranslateFormat(e.Message.Description, e.Message.Code)),
    ];

    private static IeEmployeeCorrectionCard Card(IeEmployeeCorrection correction)
    {
        string text = correction.IsWrongPpsn
            ? "Revenue has {0}'s payslips under PPSN {1}. Argo Books deletes them and sends them again under {2}: {3} files to send in ROS.".TranslateFormat(
                correction.Name, IeIds.MaskPpsn(correction.OldPpsn), IeIds.MaskPpsn(correction.NewPpsn), correction.Files.Count)
            : "Revenue has {0}'s payslips under details that have changed since. Argo Books sends {1} correction files so Revenue's record matches.".TranslateFormat(
                correction.Name, correction.Files.Count);
        return new IeEmployeeCorrectionCard(correction.EmployeeId, "{0}'s details changed".TranslateFormat(correction.Name), text, correction);
    }

    /// <summary>Saves the row's file for ROS and logs it as ready to send, as one undo step.</summary>
    [RelayCommand]
    private async Task Download(IeSubmissionRow? row)
    {
        if (row == null || !_services.Allowed() || Data is not { } data)
            return;
        ClearMessages();

        switch (row.Kind)
        {
            case IeSubmissionRowKind.Run when row.PayRun is { } run:
            {
                if (IePayrollSubmissionFile.For(data, run, Now, IeFilingServices.Version) is not { } file || IePayrollSubmissionFile.Problems(file).Count > 0)
                {
                    Refresh();
                    return;
                }
                if (await Save("Save the payroll submission file".Translate(), file.FileName, IePayrollSubmissionFile.Bytes(file)))
                    Record("Download payroll submission".Translate(), [IePayrollSubmissionFile.Record(data, file)]);
                break;
            }
            case IeSubmissionRowKind.Deletion when row.PayRun is { } run:
            {
                if (IeCorrections.ForVoid(data, run, Now, IeFilingServices.Version) is not { } deletion || IePayrollSubmissionFile.Problems(deletion).Count > 0)
                {
                    Refresh();
                    return;
                }
                if (!await Save("Save the deletion file".Translate(), deletion.FileName, IePayrollSubmissionFile.Bytes(deletion)))
                    return;
                var changes = new List<IeFilingChange> { IePayrollSubmissionFile.Record(data, deletion) };
                if (IeCorrections.WithdrawUnsent(data, run) is { } withdrawn)
                    changes.Add(withdrawn);
                Record("Download deletion file".Translate(), changes);
                break;
            }
            case IeSubmissionRowKind.Correction when row.Submission is { } waiting && _madeThisSession.TryGetValue(waiting.SubmissionId, out var made):
                await Save("Save the correction file".Translate(), made.FileName, made.Bytes);
                break;
            case IeSubmissionRowKind.EnhancedReporting when row.ErrPeriod is { } period:
            {
                DateTime day = period.PaymentDate ?? period.Month!.Value;
                if (_services.RatesFor(day) is not { } rates
                    || IeEnhancedReportingFile.For(data, day, rates, Now, IeFilingServices.Version) is not { } file
                    || IeEnhancedReportingFile.Problems(file).Count > 0)
                {
                    Refresh();
                    return;
                }
                if (await Save("Save the Enhanced Reporting file".Translate(), file.FileName, IeEnhancedReportingFile.Bytes(file)))
                    Record("Download Enhanced Reporting file".Translate(), [IeEnhancedReportingFile.Record(data, file)]);
                break;
            }
        }
    }

    private async Task<bool> Save(string title, string fileName, byte[] bytes)
    {
        IeSavedFile saved = await _services.Files.SaveJsonAsync(title, fileName, bytes);
        StatusMessage = saved.Message ?? string.Empty;
        return saved.Written;
    }

    /// <summary>Reads the response ROS downloaded after Sign and Submit and stores it against the row's submission, logging the file first when it hadn't been downloaded.</summary>
    [RelayCommand]
    private async Task ImportResponse(IeSubmissionRow? row)
    {
        if (row?.PayRun is not { } run || !_services.Allowed() || Data is not { } data)
            return;
        ClearMessages();

        IeChosenFiles chosen = await _services.Files.OpenAsync("Choose the response file from ROS".Translate(), "ROS response file".Translate(), ["*.json"], many: false);
        if (chosen.Error != null)
        {
            Error = chosen.Error;
            return;
        }
        if (chosen.Files.FirstOrDefault() is not { } response)
            return;

        var changes = new List<IeFilingChange>();
        IeSubmission? submission = row.Submission;
        if (submission == null)
        {
            IePayrollSubmission? file = row.Kind == IeSubmissionRowKind.Deletion
                ? IeCorrections.ForVoid(data, run, Now, IeFilingServices.Version)
                : IePayrollSubmissionFile.For(data, run, Now, IeFilingServices.Version);
            if (file == null || IePayrollSubmissionFile.Problems(file).Count > 0)
            {
                Refresh();
                return;
            }
            IeFilingChange made = IePayrollSubmissionFile.Record(data, file);
            changes.Add(made);
            if (row.Kind == IeSubmissionRowKind.Deletion && IeCorrections.WithdrawUnsent(data, run) is { } withdrawn)
                changes.Add(withdrawn);
            submission = made.Submission!;
        }

        IeResponseRead read = IeSubmissionResponseImporter.Read(data, submission, response.Text, Now);
        if (read.Stop is { } stop)
        {
            foreach (IeFilingChange change in Enumerable.Reverse(changes))
                change.Undo();
            Error = IeFilingText.Sentence(IeSubmissionResponseImporter.Sentence(stop), stop.Args);
            Refresh();
            return;
        }

        changes.Add(IeSubmissionResponseImporter.Apply(data, read));
        Record("Import response".Translate(), changes);
        StatusMessage = "Response imported: {0}.".TranslateFormat(IeSubmissionResponseImporter.Sentence(read.Status).Translate());
    }

    /// <summary>Marks the row's file as uploaded in ROS without a response yet.</summary>
    [RelayCommand]
    private void MarkSent(IeSubmissionRow? row)
    {
        if (row == null || !_services.Allowed() || Data is not { } data)
            return;
        ClearMessages();

        if (row.Kind == IeSubmissionRowKind.EnhancedReporting)
        {
            if (row.ErrPeriod?.LastFile is { SentAt: null } file)
                Record("Mark as sent".Translate(), [IeEnhancedReportingFile.MarkSent(data, file.SubmissionId, Now)]);
            return;
        }

        if (row.Submission is { Status: IeSubmissionStatus.FileReady } submission)
            Record("Mark as sent".Translate(), [IeSubmissionResponseImporter.MarkSent(data, submission, Now)]);
    }

    [RelayCommand]
    private void Correct(IeSubmissionRow? row)
    {
        if (row?.PayRun is { } run && _services.Allowed())
            StartCorrection(run);
    }

    /// <summary>Saves the files that bring Revenue's record of the employee into line, and logs each one saved, as one undo step.</summary>
    [RelayCommand]
    private async Task MakeEmployeeCorrection(IeEmployeeCorrectionCard? card)
    {
        if (card == null || !_services.Allowed() || Data is not { } data)
            return;
        ClearMessages();

        IeEmployeeCorrection fresh = IeCorrections.ForEmployee(data, card.EmployeeId, SelectedYear, Now, IeFilingServices.Version);
        List<string> problems = [.. fresh.Files.SelectMany(IePayrollSubmissionFile.Problems)
            .Select(p => IeFilingText.Sentence(IePayrollSubmissionFile.Sentence(p), p.Args)).Distinct()];
        if (problems.Count > 0)
        {
            Error = string.Join(Environment.NewLine, problems);
            return;
        }

        var changes = new List<IeFilingChange>();
        foreach (IePayrollSubmission file in fresh.Files)
        {
            byte[] bytes = IePayrollSubmissionFile.Bytes(file);
            if (!await Save("Save the correction file".Translate(), file.FileName, bytes))
                break;
            changes.Add(IePayrollSubmissionFile.Record(data, file));
            _madeThisSession[file.SubmissionId] = (file.FileName, bytes);
        }

        if (changes.Count == 0)
            return;
        if (changes.Count == fresh.Files.Count && fresh.MyEnquiries is { } message)
            MyEnquiries = message;
        Record("Correct {0}'s payslips".TranslateFormat(fresh.Name), changes);
    }

    [RelayCommand]
    private async Task CopyMyEnquiries()
    {
        if (MyEnquiries.Length == 0)
            return;
        StatusMessage = await _copy(MyEnquiries) ? "Copied.".Translate() : "Could not copy the message.".Translate();
    }
}
