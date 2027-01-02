using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Co;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One nómina electrónica document in the month's list.</summary>
public partial class CoNominaRow : ObservableObject
{
    public CoNominaDocument Document { get; init; } = null!;

    public string Number { get; init; } = string.Empty;

    /// <summary>The start and end of the CUNE, enough to match it against DIAN's catalogue.</summary>
    public string ShortCune { get; init; } = string.Empty;

    public string Employee { get; init; } = string.Empty;

    public string IdNumber { get; init; } = string.Empty;

    public string Earned { get; init; } = string.Empty;

    public string Deductions { get; init; } = string.Empty;

    public string Net { get; init; } = string.Empty;

    public string Status { get; init; } = string.Empty;

    public string StatusDetail { get; init; } = string.Empty;

    /// <summary>What DIAN or Dataico said was wrong, or why the document couldn't go yet.</summary>
    public string? Problem { get; init; }

    public bool HasProblem => !string.IsNullOrEmpty(Problem);

    public bool IsAccepted { get; init; }

    public bool IsReplaced { get; init; }

    public bool CanAdjust { get; init; }

    public Action<CoNominaRow>? OnAdjust { get; init; }

    [RelayCommand]
    private void Adjust() => OnAdjust?.Invoke(this);
}

/// <summary>A detail a nota de ajuste changes: what the document said, and what the replacement says.</summary>
public partial class CoNominaAdjustField : ObservableObject
{
    public string Label { get; init; } = string.Empty;

    public string Was { get; init; } = string.Empty;

    [ObservableProperty]
    private string _now = string.Empty;

    /// <summary>A figure the replacement takes from the month's pay run rather than from what is typed here.</summary>
    public bool IsReadOnly { get; init; }

    public bool IsChanged => Now != Was;

    partial void OnNowChanged(string value) => OnPropertyChanged(nameof(IsChanged));
}

/// <summary>The month's nómina electrónica: one document per employee sent to DIAN through the business's proveedor tecnológico, and the notas de ajuste that replace or delete one.</summary>
public partial class CoNominaModalViewModel : ViewModelBase
{
    private readonly List<DateTime> _months = [];
    private CoNominaDocument? _adjusting;

    public event EventHandler? Changed;

    public DateTime? AsOf { get; set; }

    /// <summary>Sends the documents through the business's Dataico account; a test hands in its own.</summary>
    internal CoNominaSender Sender { get; set; } = new();

    internal Func<Task> Save { get; set; } = SaveCompanyAsync;

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    private static string Money(decimal amount) => EmployeesPageViewModel.CoMoney(amount);

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<string> MonthChoices { get; } = [];

    [ObservableProperty]
    private int _monthIndex = -1;

    [ObservableProperty]
    private string _statusTitle = string.Empty;

    [ObservableProperty]
    private string _statusLine = string.Empty;

    [ObservableProperty]
    private bool _isAllAccepted;

    public ObservableCollection<CoNominaRow> Rows { get; } = [];

    [ObservableProperty]
    private bool _canSend;

    [ObservableProperty]
    private string _sendText = string.Empty;

    [ObservableProperty]
    private bool _isAdjusting;

    [ObservableProperty]
    private string _adjustTitle = string.Empty;

    public IReadOnlyList<string> AdjustKinds { get; } = ["Replace it (reemplazar)".Translate(), "Delete it (eliminar)".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReplacing))]
    private int _adjustKindIndex;

    public bool IsReplacing => AdjustKindIndex == 0;

    public ObservableCollection<CoNominaAdjustField> AdjustFields { get; } = [];

    [ObservableProperty]
    private string _adjustNumber = string.Empty;

    [ObservableProperty]
    private string _adjustCites = string.Empty;

    [ObservableProperty]
    private string _adjustNote = string.Empty;

    [ObservableProperty]
    private string _adjustReason = string.Empty;

    public void Open()
    {
        var current = new DateTime(Today.Year, Today.Month, 1);
        _months.Clear();
        MonthChoices.Clear();
        foreach (DateTime month in new[] { current.AddMonths(-2), current.AddMonths(-1), current })
        {
            _months.Add(month);
            MonthChoices.Add(PayrollDateText.MonthYear(month));
        }
        IsAdjusting = false;
        MonthIndex = -1;
        MonthIndex = Data != null && CoPayrollService.LinesFor(Data, current).Count == 0 ? 1 : 2;
        IsOpen = true;
    }

    /// <summary>Opens the nota de ajuste panel on a document, for a test or the screens tool.</summary>
    public void OpenAdjustment(string number) => StartAdjusting(Rows.Single(r => r.Number == number));

    private DateTime Month => _months[Math.Clamp(MonthIndex, 0, _months.Count - 1)];

    partial void OnMonthIndexChanged(int value)
    {
        if (value >= 0 && _months.Count > 0)
            Load();
    }

    [RelayCommand]
    private void RequestClose() => IsOpen = false;

    private void Load()
    {
        if (Data is not { } data)
            return;
        string provider = data.Settings.EInvoicing?.Colombia?.Provider is { Length: > 0 } name ? name : "your proveedor tecnológico".Translate();
        List<PayRunLine> lines = CoPayrollService.LinesFor(data, Month);
        List<CoNominaDocument> documents = CoPayrollService.Documents(data, Month).OrderBy(d => d.Kind != CoNominaKind.Individual).ThenBy(d => d.Number).ToList();
        DateTime due = CoPayrollService.NominaDueDate(Month);
        string? standingId = CoPayrollService.StandingRun(data, Month)?.Id;

        Rows.Clear();
        foreach (CoNominaDocument document in documents)
        {
            string? replacedBy = documents.FirstOrDefault(d => d.Adjusts == document.Number && d.Status == CoNominaStatus.Accepted)?.Number;
            bool adjusted = documents.Any(d => d.Adjusts == document.Number);
            bool rerun = document is { Status: CoNominaStatus.Accepted, Kind: not CoNominaKind.Delete, RunId: { } runId } && runId != standingId && !adjusted;
            Rows.Add(new CoNominaRow
            {
                Document = document,
                Number = document.Number,
                ShortCune = document.Cune.Length > 12 ? $"CUNE {document.Cune[..6]}…{document.Cune[^6..]}" : string.Empty,
                Employee = document.EmployeeName,
                IdNumber = EmployeeDisplayItem.CoDocumentText(DocumentTypeOf(data, document), document.DocumentNumber),
                Earned = Money(document.Earned),
                Deductions = Money(document.Deductions),
                Net = Money(document.Earned - document.Deductions),
                Status = document.Status switch
                {
                    CoNominaStatus.Accepted => "Accepted".Translate(),
                    CoNominaStatus.Replaced => "Replaced".Translate(),
                    CoNominaStatus.Deleted => "Deleted".Translate(),
                    CoNominaStatus.Rejected => "Rejected".Translate(),
                    CoNominaStatus.Sent => "Waiting for DIAN".Translate(),
                    _ => "Not sent".Translate(),
                },
                StatusDetail = document.Status switch
                {
                    CoNominaStatus.Replaced when replacedBy != null => "by {0}".TranslateFormat(replacedBy),
                    CoNominaStatus.Accepted when document.Test => "in DIAN's test environment".Translate(),
                    CoNominaStatus.Accepted when document.Adjusts != null => "replaces {0}".TranslateFormat(document.Adjusts),
                    CoNominaStatus.Accepted when document.AcceptedAt is { } at => PayrollDateText.DayMonth(at.Date) + " " + at.ToString("HH:mm"),
                    _ => string.Empty,
                },
                Problem = rerun
                    ? "{0} was run again after DIAN accepted this. Send a nota de ajuste to replace it.".TranslateFormat(PayrollDateText.MonthName(Month))
                    : document.Problem?.Translate(),
                IsAccepted = document.Status == CoNominaStatus.Accepted,
                IsReplaced = document.Status is CoNominaStatus.Replaced or CoNominaStatus.Deleted,
                CanAdjust = document.Status == CoNominaStatus.Accepted && !adjusted,
                OnAdjust = StartAdjusting,
            });
        }

        int people = lines.Select(l => l.EmployeeId).Distinct().Count();
        int standing = documents.Where(d => d.Status == CoNominaStatus.Accepted).Select(d => d.EmployeeId).Distinct().Count();
        IsAllAccepted = people > 0 && standing == people;
        int toSend = lines.Select(l => l.EmployeeId).Distinct().Count(id => documents.All(d => d.EmployeeId != id))
                     + documents.Count(d => d.Status is CoNominaStatus.Draft or CoNominaStatus.Rejected);
        bool waiting = documents.Any(d => d.Status == CoNominaStatus.Sent);
        CanSend = toSend > 0 || waiting;
        SendText = toSend > 0 ? "Send {0} documents to DIAN".TranslateFormat(toSend) : "Check DIAN's answer".Translate();

        if (people == 0)
        {
            StatusTitle = "No payroll for {0}".TranslateFormat(PayrollDateText.MonthYear(Month));
            StatusLine = "Run the month's payroll first. Each employee paid gets one document.".Translate();
        }
        else if (documents.Count == 0)
        {
            StatusTitle = "Ready to send".Translate();
            StatusLine = "{0} documents for {1}, one per employee, through {2}. DIAN must have them by {3}.".TranslateFormat(
                people, PayrollDateText.MonthName(Month), provider, PayrollDateText.LongDate(due));
        }
        else if (documents.All(d => d.Status == CoNominaStatus.Draft))
        {
            StatusTitle = "Not sent yet".Translate();
            StatusLine = documents.First().Problem?.Translate() ?? "DIAN must have them by {0}.".TranslateFormat(PayrollDateText.LongDate(due));
        }
        else
        {
            DateTimeOffset sent = documents.Where(d => d.Kind == CoNominaKind.Individual).Min(d => d.IssuedAt);
            StatusTitle = IsAllAccepted
                ? "DIAN accepted all {0} for {1}".TranslateFormat(people, PayrollDateText.MonthName(Month))
                : "{0} of {1} accepted for {2}".TranslateFormat(standing, people, PayrollDateText.MonthName(Month));
            StatusLine = "Sent through {0} on {1} at {2}, before the {3} deadline. To correct one, send a nota de ajuste from its row.".TranslateFormat(
                provider, PayrollDateText.LongDate(sent.Date), sent.ToString("HH:mm"), PayrollDateText.DayMonth(due));
        }
    }

    /// <summary>Numbers a document for each employee paid who has none, saves, then sends every one not yet accepted and reads DIAN's answers.</summary>
    [RelayCommand]
    private async Task Send()
    {
        if (Data is not { } data)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ??= new CoPayrollSetup();
        CoPayrollFilingRecords records = data.CoPayrollFilings ??= new CoPayrollFilingRecords();
        DateTime month = Month;
        foreach (PayRunLine line in CoPayrollService.LinesFor(data, month).Where(l => records.Documents.All(d => d.Month != month || d.EmployeeId != l.EmployeeId)))
        {
            CoEmployee? co = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId)?.Co;
            records.Documents.Add(new CoNominaDocument
            {
                Number = setup.NominaPrefix + setup.NextNominaNumber++,
                Kind = CoNominaKind.Individual,
                Month = month,
                EmployeeId = line.EmployeeId,
                EmployeeName = line.EmployeeName,
                DocumentNumber = co?.DocumentNumber ?? string.Empty,
                Earned = CoPayrollService.NominaEarned(data, line.EmployeeId, month, line.Co!),
                Deductions = line.Co!.Deductions,
                Status = CoNominaStatus.Draft,
                IssuedAt = Now(),
                RunId = CoPayrollService.StandingRun(data, month)?.Id,
            });
        }
        await SendAndSave(data, records.Documents.Where(d => d.Month == month && d.Status is CoNominaStatus.Draft or CoNominaStatus.Rejected or CoNominaStatus.Sent));
    }

    private async Task SendAndSave(CompanyData data, IEnumerable<CoNominaDocument> documents)
    {
        List<CoNominaDocument> pending = documents.ToList();
        // The numbers are saved before anything goes, so a number DIAN has seen is never handed out again.
        await Save();
        await Sender.SendAsync(data, pending);
        await Save();
        Load();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static DateTimeOffset Now() => DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-5));

    private static string DocumentTypeOf(CompanyData data, CoNominaDocument document) =>
        data.Employees.FirstOrDefault(e => e.Id == document.EmployeeId)?.Co?.DocumentType ?? "13";

    /// <summary>The month's standing pay run line for the document's employee, which a replacement carries to DIAN.</summary>
    private static (PayRun Run, CoPayLine Line)? StandingLine(CompanyData data, CoNominaDocument document) =>
        CoPayrollService.StandingRun(data, document.Month) is { } run && run.Lines.FirstOrDefault(l => l.EmployeeId == document.EmployeeId)?.Co is { } line
            ? (run, line)
            : null;

    private static async Task SaveCompanyAsync()
    {
        if (App.CompanyManager is not { } manager)
            return;
        manager.MarkChangedWithoutUndo();
        App.SuppressNextSavedFeedback();
        try
        {
            await manager.SaveCompanyAsync();
        }
        catch (Exception ex)
        {
            App.ReportInvoiceSaveFailure(ex);
        }
    }

    private void StartAdjusting(CoNominaRow row)
    {
        if (Data is not { } data)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ?? new CoPayrollSetup();
        CoNominaDocument document = row.Document;
        _adjusting = document;
        CoEmployee? co = data.Employees.FirstOrDefault(e => e.Id == document.EmployeeId)?.Co;
        AdjustTitle = "Nota de ajuste to {0}, {1}".TranslateFormat(document.Number, document.EmployeeName);
        AdjustKindIndex = 0;
        AdjustNumber = setup.AdjustmentPrefix + setup.NextAdjustmentNumber;
        AdjustCites = "Cites CUNE {0}".TranslateFormat(document.Cune);
        (PayRun Run, CoPayLine Line)? standing = StandingLine(data, document);
        decimal earned = standing is { } now ? CoPayrollService.NominaEarned(data, document.EmployeeId, document.Month, now.Line) : document.Earned;
        AdjustFields.Clear();
        AdjustFields.Add(new CoNominaAdjustField
        {
            Label = CoEmployee.DocumentName(co?.DocumentType),
            Was = EmployeeDisplayItem.CoDots(document.DocumentNumber),
            Now = EmployeeDisplayItem.CoDots(co?.DocumentNumber ?? document.DocumentNumber),
        });
        AdjustFields.Add(new CoNominaAdjustField { Label = "Earned".Translate(), Was = Money(document.Earned), Now = Money(earned), IsReadOnly = true });
        AdjustFields.Add(new CoNominaAdjustField
        {
            Label = "Deductions".Translate(), Was = Money(document.Deductions), Now = Money(standing?.Line.Deductions ?? document.Deductions), IsReadOnly = true
        });
        AdjustReason = string.Empty;
        AdjustNote = standing == null
            ? "{0} has no approved pay run now. Run the month again to replace {1}, or delete it.".TranslateFormat(PayrollDateText.MonthYear(document.Month), document.Number)
            : "The replacement carries the whole month again from its pay run. To change the pay, void the run and run the month again first. {0} can't be used again."
                .TranslateFormat(document.Number);
        IsAdjusting = true;
    }

    [RelayCommand]
    private void CancelAdjusting() => IsAdjusting = false;

    [RelayCommand]
    private async Task SendAdjustment()
    {
        if (Data is not { } data || _adjusting is not { } original)
            return;
        CoPayrollSetup setup = data.Settings.Company.CoPayroll ??= new CoPayrollSetup();
        CoPayrollFilingRecords records = data.CoPayrollFilings ??= new CoPayrollFilingRecords();
        (PayRun Run, CoPayLine Line)? standing = StandingLine(data, original);
        if (IsReplacing && standing == null)
            return;
        string idNumber = new(AdjustFields[0].Now.Where(char.IsAsciiDigit).ToArray());
        CoNominaDocument adjustment = original with
        {
            Number = setup.AdjustmentPrefix + setup.NextAdjustmentNumber++,
            Kind = IsReplacing ? CoNominaKind.Replace : CoNominaKind.Delete,
            DocumentNumber = IsReplacing ? idNumber : original.DocumentNumber,
            Earned = standing is { } now && IsReplacing ? CoPayrollService.NominaEarned(data, original.EmployeeId, original.Month, now.Line) : original.Earned,
            Deductions = standing is { } run && IsReplacing ? run.Line.Deductions : original.Deductions,
            RunId = IsReplacing ? standing!.Value.Run.Id : original.RunId,
            Cune = string.Empty,
            Status = CoNominaStatus.Draft,
            IssuedAt = Now(),
            AcceptedAt = null,
            Problem = null,
            Test = false,
            Xml = null,
            Adjusts = original.Number,
            AdjustsCune = original.Cune,
            Reason = string.IsNullOrWhiteSpace(AdjustReason) ? null : AdjustReason.Trim(),
        };
        records.Documents.Add(adjustment);
        IsAdjusting = false;
        await SendAndSave(data, [adjustment]);
    }
}
