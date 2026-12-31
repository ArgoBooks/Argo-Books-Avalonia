using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One employee's row in the MyFutureFund table.</summary>
public sealed record IeEnrolmentRow(string EmployeeId, string Employee, string Status, string? Since, string? Rates, string? Gross);

/// <summary>A pay date's contribution file for NAERSA: who it carries, what it comes to, and the buttons to send it.</summary>
public sealed record IeMffCard
{
    public required string RunId { get; init; }

    public required string FileTitle { get; init; }

    public required string FileLine { get; init; }

    public required string FileSplit { get; init; }

    public required string FileTotal { get; init; }

    /// <summary>A change or a deletion of a file already uploaded, said in a sentence.</summary>
    public string FileNote { get; init; } = string.Empty;

    public bool HasFileNote => FileNote.Length > 0;

    /// <summary>The late line after the deadline on the pay date with no upload marked.</summary>
    public string LateLine { get; init; } = string.Empty;

    public bool IsLate => LateLine.Length > 0;

    /// <summary>What stops the file being made.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public bool HasProblems => Problems.Count > 0;

    /// <summary>Each contribution to type into the portal, the PPSN masked.</summary>
    public IReadOnlyList<string> PortalLines { get; init; } = [];

    public bool HasPortalLines => PortalLines.Count > 0;

    public bool CanDownload { get; init; }

    public bool CanMarkUploaded { get; init; }

    /// <summary>The pay date a Due dates row opened the window on.</summary>
    public bool IsHighlighted { get; init; }

    internal DateTime PayDate { get; init; }
}

/// <summary>MyFutureFund auto-enrolment (IE12): who NAERSA has enrolled, the pay date's contribution file and the payment to NAERSA.</summary>
public partial class IeAutoEnrolmentModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly IeFilingServices _services;
    private readonly IePaymentCards _cards;
    private DateTime? _payDate;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    /// <param name="hasPayroll">Whether the payroll plan is held; the app's own check unless a test gives one.</param>
    /// <param name="files">The save and open dialogs; the app's own unless a test gives others.</param>
    /// <param name="now">Now in Irish time, which NAERSA's 18:30 deadline is in.</param>
    public IeAutoEnrolmentModalViewModel(DateTime? asOf = null, IePayrollRateService? rates = null, Func<bool>? hasPayroll = null, IIeFileDialogs? files = null,
        Func<DateTime>? now = null)
    {
        AsOf = asOf;
        _services = new IeFilingServices(rates, hasPayroll, files, now);
        _cards = new IePaymentCards(_services, () => Today, AfterChange);
    }

    public DateTime? AsOf { get; set; }

    private DateTime Now => _services.Now(AsOf);

    private DateTime Today => (AsOf ?? Now).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised after an AEPN import, an upload or a payment changes, so the pages refresh.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The pay date a Due dates row asked about, or null.</summary>
    public DueDateRow? OpenedFrom { get; private set; }

    [ObservableProperty]
    private string _importedLine = string.Empty;

    public ObservableCollection<IeEnrolmentRow> Rows { get; } = [];

    /// <summary>A card for each pay date with a contribution file to send, newest first.</summary>
    public ObservableCollection<IeMffCard> Files { get; } = [];

    public bool HasFiles => Files.Count > 0;

    public bool HasNoFiles => Files.Count == 0;

    [ObservableProperty]
    private string _howToSend = string.Empty;

    /// <summary>What the last AEPN import said: new enrolments to tell, opt-outs, skipped entries, NAERSA's own messages.</summary>
    public ObservableCollection<string> ImportNotes { get; } = [];

    public bool HasImportNotes => ImportNotes.Count > 0;

    /// <summary>The payments to NAERSA still owed, then the latest paid.</summary>
    public ObservableCollection<IePaymentCard> Payments { get; } = [];

    public bool HasPayments => Payments.Count > 0;

    /// <summary>The AEPN imports and the files marked as uploaded, newest first.</summary>
    public ObservableCollection<string> History { get; } = [];

    public bool HasHistory => History.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => Error.Length > 0;

    public void Open()
    {
        if (!_services.Allowed())
            return;
        OpenedFrom = null;
        _payDate = null;
        StatusMessage = string.Empty;
        Error = string.Empty;
        ImportNotes.Clear();
        Refresh();
        IsOpen = true;
    }

    /// <summary>Opens on the pay date a Due dates row is about.</summary>
    public void OpenFor(DueDateRow row)
    {
        Open();
        if (!IsOpen)
            return;
        OpenedFrom = row;
        string[] parts = row.Id.Split(':');
        if (parts.Length >= 3 && DateTime.TryParseExact(parts[2], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime payDate))
            _payDate = payDate;
        Refresh();
    }

    /// <summary>Tells the pages something changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private void AfterChange()
    {
        App.CompanyManager?.MarkAsChanged();
        if (IsOpen)
            Refresh();
        RaiseChanged();
    }

    /// <summary>Builds the window again from the company as it stands.</summary>
    public void Refresh()
    {
        Rows.Clear();
        Files.Clear();
        Payments.Clear();
        History.Clear();
        if (Data is { } data)
        {
            IePayrollRateTable? rates = _services.RatesFor(Today);
            IePayrollSetup setup = data.Settings.Company.IePayroll ?? new IePayrollSetup();
            TimeSpan deadline = rates?.MyFutureFund.PayDateDeadline is { Ticks: > 0 } given ? given : IeMyFutureFundFile.DefaultDeadline;

            ImportedLine = IeAepnImporter.LastImport(data) is { } last
                ? "AEPN imported {0} at {1}".TranslateFormat(IeEmployeeText.CardDate(last.ImportedAt), Time(last.ImportedAt))
                : "No AEPN imported yet".Translate();
            if (rates != null)
                RefreshRows(data, rates);
            RefreshFiles(data, setup, deadline);
            HowToSend = HowTo(setup, deadline);
            RefreshPayments(data);
            RefreshHistory(data);
        }

        OnPropertyChanged(nameof(HasFiles));
        OnPropertyChanged(nameof(HasNoFiles));
        OnPropertyChanged(nameof(HasImportNotes));
        OnPropertyChanged(nameof(HasPayments));
        OnPropertyChanged(nameof(HasHistory));
    }

    private static string Time(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private void RefreshRows(CompanyData data, IePayrollRateTable rates)
    {
        DateTime yearStart = new(Today.Year, 1, 1);
        var rows = new List<(bool Enrolled, IeEnrolmentRow Row)>();
        foreach (Employee employee in data.Employees.Where(e => e.Ie != null && !(IeWorkCalendar.LastDay(e) < yearStart)))
        {
            IeEnrolment enrolment = IeAepnImporter.Enrolment(employee, Today, rates.MyFutureFund);
            string status = enrolment.Sentence.TranslateFormat([.. enrolment.Args.Select(IeFilingText.Arg)]);
            if (!enrolment.IsEnrolled)
            {
                rows.Add((false, new IeEnrolmentRow(employee.Id, employee.Name, status, null, null, null)));
                continue;
            }

            decimal gross = data.PayRuns
                .Where(r => IePayrollService.Stands(r) && r.PayDate.Year == Today.Year)
                .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id))
                .Sum(l => l.Ie?.MyFutureFund?.Gross ?? 0m);
            rows.Add((true, new IeEnrolmentRow(employee.Id, employee.Name, status,
                enrolment.Since is { } since ? IeEmployeeText.CardDate(since) : null,
                "{0}, {1}".TranslateFormat(IeEmployeeText.Percent(enrolment.EmployeeRate), IeEmployeeText.Percent(enrolment.EmployerRate)),
                IeEmployeeText.Amount(gross))));
        }

        foreach ((_, IeEnrolmentRow row) in rows.OrderByDescending(r => r.Enrolled))
            Rows.Add(row);
    }

    private void RefreshFiles(CompanyData data, IePayrollSetup setup, TimeSpan deadline)
    {
        IEnumerable<PayRun> runs = data.PayRuns
            .Where(r => r.Status is PayRunStatus.Approved or PayRunStatus.Void && string.IsNullOrEmpty(r.VoidsPayRunId)
                        && r.Lines.Any(l => l.Ie?.MyFutureFund != null))
            .OrderByDescending(r => r.PayDate)
            .ThenByDescending(r => r.ApprovedAt ?? r.CreatedAt);
        foreach (PayRun run in runs)
        {
            if (IeMyFutureFundFile.For(data, run, Now, IeFilingServices.Version, deadline: deadline) is { } file)
                Files.Add(Card(data, run, file, setup, deadline));
        }

        if (_payDate is { } wanted && Files.FirstOrDefault(f => f.PayDate == wanted.Date) is { } focused)
        {
            Files.Remove(focused);
            Files.Insert(0, focused);
        }
    }

    private IeMffCard Card(CompanyData data, PayRun run, IeMffSubmission file, IePayrollSetup setup, TimeSpan deadline)
    {
        List<string> problems = [.. IeMyFutureFundFile.Problems(file).Select(p => IeFilingText.Sentence(IeMyFutureFundFile.Sentence(p), p.Args))];
        bool typed = setup.MffSending == IeMffSending.TypeIntoPortal;
        string line = string.Join(" · ", file.Lines.Select(l =>
        {
            string amounts = "{0} {1} and {2}".TranslateFormat(l.Name, IeEmployeeText.Amount(l.Employee), IeEmployeeText.Amount(l.Employer));
            if (l.RemovesExitDate)
                return "{0}, taking away their exit date".TranslateFormat(amounts);
            return l.ExitDate != null ? "{0}, with their exit date".TranslateFormat(amounts) : amounts;
        }));

        string note = file.IsDeletion
            ? "This file takes back the contributions sent for this pay date, because the pay run was voided.".Translate()
            : file.IsChange ? "This file changes the one already uploaded for this pay date.".Translate() : string.Empty;

        return new IeMffCard
        {
            RunId = run.Id,
            FileTitle = "{0} · pay date {1}".TranslateFormat(RunTitle(run), PayrollDateText.WithDay(run.PayDate, IeEmployeeText.CardDate(run.PayDate))),
            FileLine = line,
            FileSplit = "€{0} from them and €{1} from you".TranslateFormat(IeEmployeeText.Amount(file.TotalEmployee), IeEmployeeText.Amount(file.TotalEmployer)),
            FileTotal = IeEmployeeText.Euros(file.Total),
            FileNote = note,
            LateLine = IeMyFutureFundFile.IsLate(data, run, Now, deadline) ? IeMyFutureFundFile.LateSentence.Translate() : string.Empty,
            Problems = problems,
            PortalLines = typed
                ? [.. file.Lines.Select(l => "{0} ({1}): gross {2}, {3} from them and {4} from you".TranslateFormat(l.Name, IeIds.MaskPpsn(l.Ppsn),
                    IeEmployeeText.Amount(l.Gross), IeEmployeeText.Amount(l.Employee), IeEmployeeText.Amount(l.Employer)))]
                : [],
            CanDownload = problems.Count == 0 && !typed,
            CanMarkUploaded = problems.Count == 0,
            IsHighlighted = _payDate?.Date == run.PayDate.Date,
            PayDate = run.PayDate.Date,
        };
    }

    /// <summary>"Week 5", "Period 3" or "January", with the run's number when it is a second run on the date.</summary>
    private static string RunTitle(PayRun run)
    {
        IePayLineInfo info = IePayLineInfo.Of(run);
        string text = info.Frequency switch
        {
            PayFrequency.Weekly => "Week {0}".TranslateFormat(info.Period),
            PayFrequency.Biweekly or PayFrequency.FourWeekly => "Period {0}".TranslateFormat(info.Period),
            _ => PayrollDateText.MonthName(info.Period is >= 1 and <= 12 ? new DateTime(run.PayDate.Year, info.Period, 1) : run.PayDate),
        };
        return info.Sequence > 1 ? "{0}, run {1}".TranslateFormat(text, info.Sequence) : text;
    }

    private static string HowTo(IePayrollSetup setup, TimeSpan deadline)
    {
        string time = new DateTime(1, 1, 1).Add(deadline).ToString("HH:mm", CultureInfo.InvariantCulture);
        bool typed = setup.MffSending == IeMffSending.TypeIntoPortal;
        bool card = setup.PayNaersa == IePayNaersa.Card;
        string sentence = (typed, card) switch
        {
            (true, true) => "log in to the MyFutureFund employer portal with your ROS certificate, type in these contributions and pay by card, both by {0} on the pay date. Changes after {0} aren't accepted.",
            (true, false) => "log in to the MyFutureFund employer portal with your ROS certificate, type in these contributions and pay by Direct Debit, both by {0} on the pay date. Changes after {0} aren't accepted.",
            (false, true) => "log in to the MyFutureFund employer portal with your ROS certificate, upload this file and pay by card, both by {0} on the pay date. Changes after {0} aren't accepted.",
            _ => "log in to the MyFutureFund employer portal with your ROS certificate, upload this file and pay by Direct Debit, both by {0} on the pay date. Changes after {0} aren't accepted.",
        };
        return sentence.TranslateFormat(time);
    }

    private void RefreshPayments(CompanyData data)
    {
        List<IeDue> naersa = [.. IeRemittances.Dues(data, Today.Year, _services.Rates).Where(d => d.Payee == IePayee.Naersa)];
        IEnumerable<IeDue> shown = naersa.Where(d => !d.IsPaid).OrderBy(d => d.DueOn)
            .Concat(naersa.Where(d => d.IsPaid).OrderByDescending(d => d.PeriodStart).Take(1));
        if (_payDate is { } wanted)
            shown = shown.OrderByDescending(d => d.PeriodStart.Date == wanted.Date);
        foreach (IeDue due in shown)
            Payments.Add(_cards.Card(due));
    }

    private void RefreshHistory(CompanyData data)
    {
        IePayrollFilingRecords? records = data.IePayrollFilings;
        IEnumerable<(DateTime At, string Line)> lines = (records?.AepnImports ?? [])
            .Select(i => (i.ImportedAt, "AEPN imported {0} at {1} · {2}".TranslateFormat(IeEmployeeText.CardDate(i.ImportedAt), Time(i.ImportedAt), i.FileName)))
            .Concat((records?.MffFiles ?? []).Where(f => f.UploadedAt != null)
                .Select(f => (f.UploadedAt!.Value, "{0} uploaded {1} at {2}".TranslateFormat(f.FileName, IeEmployeeText.CardDate(f.UploadedAt.Value), Time(f.UploadedAt.Value)))));
        foreach ((_, string line) in lines.OrderByDescending(l => l.At))
            History.Add(line);
    }

    private IeMffSubmission? FileFor(CompanyData data, IeMffCard card, out PayRun? run)
    {
        run = data.PayRuns.FirstOrDefault(r => r.Id == card.RunId);
        TimeSpan deadline = _services.RatesFor(Today)?.MyFutureFund.PayDateDeadline is { Ticks: > 0 } given ? given : IeMyFutureFundFile.DefaultDeadline;
        return run == null ? null : IeMyFutureFundFile.For(data, run, Now, IeFilingServices.Version, deadline: deadline);
    }

    /// <summary>Saves the pay date's contribution file for the portal and logs it, as one undo step.</summary>
    [RelayCommand]
    private async Task Download(IeMffCard? card)
    {
        if (card == null || !_services.Allowed() || Data is not { } data)
            return;
        StatusMessage = string.Empty;
        Error = string.Empty;
        if (FileFor(data, card, out _) is not { } file || IeMyFutureFundFile.Problems(file).Count > 0)
        {
            Refresh();
            return;
        }

        IeSavedFile saved = await _services.Files.SaveJsonAsync("Save the MyFutureFund contribution file".Translate(), file.FileName, IeFileBytes(file));
        StatusMessage = saved.Message ?? string.Empty;
        if (!saved.Written)
            return;

        bool hadRecords = data.IePayrollFilings != null;
        List<IeMffFile> before = [.. (data.IePayrollFilings?.MffFiles ?? []).Select(f => f with { })];
        IeMyFutureFundFile.Record(data, file);
        List<IeMffFile> after = [.. data.IePayrollFilings!.MffFiles.Select(f => f with { })];

        void Set(List<IeMffFile> files)
        {
            IePayrollFilingRecords records = data.IePayrollFilings ??= new IePayrollFilingRecords();
            records.MffFiles = [.. files.Select(f => f with { })];
            if (!hadRecords && records.IsEmpty)
                data.IePayrollFilings = null;
        }

        App.UndoRedoManager.RecordAction(new DelegateAction("Download MyFutureFund file".Translate(),
            () =>
            {
                Set(before);
                AfterChange();
            },
            () =>
            {
                Set(after);
                AfterChange();
            }));
        AfterChange();
    }

    private static byte[] IeFileBytes(IeMffSubmission file) => new System.Text.UTF8Encoding(false).GetBytes(IeMyFutureFundFile.Write(file));

    /// <summary>Marks the pay date's file as uploaded to the portal, or typed into it, as one undo step.</summary>
    [RelayCommand]
    private void MarkUploaded(IeMffCard? card)
    {
        if (card == null || !_services.Allowed() || Data is not { } data)
            return;
        StatusMessage = string.Empty;
        Error = string.Empty;
        if (FileFor(data, card, out _) is not { } file || IeMyFutureFundFile.Problems(file).Count > 0)
        {
            Refresh();
            return;
        }

        IeMffUploaded uploaded = IeMyFutureFundFile.MarkUploaded(data, file, Now);
        App.UndoRedoManager.RecordAction(new DelegateAction("Mark as uploaded".Translate(),
            () =>
            {
                uploaded.Undo();
                AfterChange();
            },
            () =>
            {
                uploaded.Redo();
                AfterChange();
            }));
        AfterChange();
    }

    /// <summary>Reads the AEPN files the portal downloaded and puts each employee's enrolment on them, as one undo step.</summary>
    [RelayCommand]
    private async Task ImportAepn()
    {
        if (!_services.Allowed() || Data is not { } data)
            return;
        StatusMessage = string.Empty;
        Error = string.Empty;

        IeChosenFiles chosen = await _services.Files.OpenAsync("Choose the AEPN file from the MyFutureFund portal".Translate(), "AEPN file".Translate(), ["*.json"], many: true);
        if (chosen.Error != null)
        {
            Error = chosen.Error;
            return;
        }
        if (chosen.Files.Count == 0)
            return;

        IeAepnImportResult result = IeAepnImporter.Read(data, [.. chosen.Files.Select(f => (f.Name, f.Text))], Now);
        if (result.Stop is { } stop)
        {
            Error = IeFilingText.Sentence(stop.Sentence, stop.Args);
            return;
        }

        IeAepnImportApplied applied = IeAepnImporter.Apply(data, result);
        App.UndoRedoManager.RecordAction(new DelegateAction("Import AEPN".Translate(),
            () =>
            {
                applied.Undo();
                AfterChange();
            },
            () =>
            {
                applied.Redo();
                AfterChange();
            }));

        ImportNotes.Clear();
        foreach (IeAepnImportNote note in result.Notes)
            ImportNotes.Add(IeFilingText.Sentence(note.Sentence, note.Args));
        StatusMessage = "AEPN imported for {0} employees.".TranslateFormat(result.Matched);
        AfterChange();
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        OpenedFrom = null;
        _payDate = null;
        StatusMessage = string.Empty;
        Error = string.Empty;
        ImportNotes.Clear();
    }
}
