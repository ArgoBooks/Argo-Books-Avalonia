using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The grant window: the award, its budget against what was spent, and the payments and reports the funder expects.</summary>
public partial class GrantModalViewModel : ViewModelBase
{
    public const int DetailsTab = 0;
    public const int BudgetTab = 1;
    public const int PaymentsTab = 2;

    private Grant? _editing;
    private string _snapshot = string.Empty;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    public event EventHandler? Saved;

    /// <summary>Raised when the report needs the signer from Nonprofit setup first.</summary>
    public event EventHandler? SetupRequested;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDetailsTab), nameof(IsBudgetTab), nameof(IsPaymentsTab))]
    private int _selectedTab;

    public bool IsDetailsTab => SelectedTab == DetailsTab;

    public bool IsBudgetTab => SelectedTab == BudgetTab;

    public bool IsPaymentsTab => SelectedTab == PaymentsTab;

    #region Details

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _nameError = string.Empty;

    [ObservableProperty]
    private List<NamedOption> _funders = [];

    [ObservableProperty]
    private NamedOption? _funder;

    [ObservableProperty]
    private string _funderReference = string.Empty;

    [ObservableProperty]
    private List<NamedOption> _funds = [];

    [ObservableProperty]
    private NamedOption? _fund;

    [ObservableProperty]
    private string _amountText = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _startDate;

    [ObservableProperty]
    private DateTimeOffset? _endDate;

    public IReadOnlyList<string> Stages { get; } = ["Applied".Translate(), "Awarded".Translate(), "Declined".Translate(), "Closed".Translate()];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApplied))]
    private int _stageIndex;

    public bool IsApplied => StageIndex == (int)GrantStage.Applied;

    [ObservableProperty]
    private DateTimeOffset? _decisionExpected;

    [ObservableProperty]
    private string _contact = string.Empty;

    [ObservableProperty]
    private string _purpose = string.Empty;

    #endregion

    #region Budget

    [ObservableProperty]
    private List<NamedOption> _periods = [];

    [ObservableProperty]
    private NamedOption? _period;

    partial void OnPeriodChanged(NamedOption? value) => FillBudget();

    [ObservableProperty]
    private List<GrantBudgetRow> _budgetRows = [];

    [ObservableProperty]
    private string _budgetTotal = string.Empty;

    [ObservableProperty]
    private string _inPeriodTotal = string.Empty;

    [ObservableProperty]
    private string _toDateTotal = string.Empty;

    [ObservableProperty]
    private string _leftTotal = string.Empty;

    [ObservableProperty]
    private string _usedTotal = string.Empty;

    [ObservableProperty]
    private string _receivedText = string.Empty;

    [ObservableProperty]
    private string _spentText = string.Empty;

    [ObservableProperty]
    private string _unspentText = string.Empty;

    [ObservableProperty]
    private string _budgetNote = string.Empty;

    [ObservableProperty]
    private bool _hasBudget;

    /// <summary>What the report for the chosen period says to the funder, such as why a line is over budget.</summary>
    [ObservableProperty]
    private string _reportNotes = string.Empty;

    partial void OnReportNotesChanged(string value)
    {
        if (_notesReport != null)
            _notes[_notesReport] = value;
    }

    [ObservableProperty]
    private bool _isReportPeriod;

    private readonly Dictionary<GrantReport, string> _notes = [];
    private GrantReport? _notesReport;

    #endregion

    #region Payments and reports

    [ObservableProperty]
    private List<GrantInstallmentRow> _installments = [];

    [ObservableProperty]
    private List<GrantReportRow> _reports = [];

    [ObservableProperty]
    private string _installmentsTotal = string.Empty;

    #endregion

    public void OpenNew()
    {
        _editing = null;
        Title = "Add grant".Translate();
        var today = NonprofitPack.Today;
        Fill(new Grant { StartDate = today, EndDate = today.AddYears(1).AddDays(-1), Stage = GrantStage.Applied });
        SelectedTab = DetailsTab;
        IsOpen = true;
    }

    public void OpenEdit(Grant grant, int tab)
    {
        _editing = grant;
        Title = grant.Name;
        Fill(grant);
        SelectedTab = tab;
        IsOpen = true;
    }

    private void Fill(Grant grant)
    {
        if (Data is not { } data)
            return;
        var ledger = new NonprofitLedger(data);
        var today = NonprofitPack.Today;

        Name = grant.Name;
        NameError = string.Empty;
        var funderIds = ledger.Books.Grants.Select(g => g.FunderId).Append(grant.FunderId).ToHashSet();
        Funders = data.Customers.Where(c => funderIds.Contains(c.Id) || !string.IsNullOrWhiteSpace(c.CompanyName))
            .OrderBy(c => c.Name).Select(c => new NamedOption { Id = c.Id, Name = c.Name }).ToList();
        Funder = Funders.FirstOrDefault(f => f.Id == grant.FunderId);
        FunderReference = grant.FunderReference ?? string.Empty;
        Funds = ledger.Books.Funds.Where(f => f.Kind == FundKind.Restricted && !f.IsClosed)
            .Select(f => new NamedOption { Id = f.Id, Name = f.Name }).ToList();
        Fund = Funds.FirstOrDefault(f => f.Id == grant.FundId);
        AmountText = grant.Amount == 0 ? string.Empty : grant.Amount.ToString("N2", CultureInfo.CurrentCulture);
        StartDate = new DateTimeOffset(grant.StartDate);
        EndDate = new DateTimeOffset(grant.EndDate);
        StageIndex = (int)grant.Stage;
        DecisionExpected = grant.DecisionExpected is { } d ? new DateTimeOffset(d) : null;
        Contact = grant.Contact ?? string.Empty;
        Purpose = grant.Purpose ?? string.Empty;

        var periods = grant.Reports.OrderBy(r => r.PeriodEnd)
            .Select((r, i) => new NamedOption { Id = i.ToString(CultureInfo.InvariantCulture), Name = PeriodName(grant, r) }).ToList();
        periods.Add(new NamedOption { Id = "all", Name = "Whole grant, {0} to {1}".TranslateFormat(Day(grant.StartDate), Day(grant.EndDate)) });
        Periods = periods;
        _notes.Clear();
        // The report being worked on next is the one a person opens the budget to check.
        var next = grant.Reports.OrderBy(r => r.PeriodEnd).ToList().FindIndex(r => r.SentOn == null);
        Period = next >= 0 ? Periods[next] : Periods[^1];

        Installments = grant.Installments.OrderBy(i => i.DueDate).Select(i =>
        {
            var revenue = i.RevenueId == null ? null : data.Revenues.FirstOrDefault(r => r.Id == i.RevenueId);
            return new GrantInstallmentRow(Day(i.DueDate), CurrencyService.Format(i.Amount), i.Condition ?? string.Empty,
                revenue != null ? "Received {0}".TranslateFormat(Day(revenue.Date)) : "Expected".Translate(), revenue != null);
        }).ToList();
        InstallmentsTotal = CurrencyService.Format(grant.Installments.Sum(i => i.Amount));
        Reports = grant.Reports.OrderBy(r => r.DueDate).Select(r => new GrantReportRow(grant, r,
            r.Kind == GrantReportKind.Final ? "Final report".Translate() : "Interim report".Translate(),
            "{0} to {1}".TranslateFormat(Day(r.PeriodStart), Day(r.PeriodEnd)), Day(r.DueDate),
            r.SentOn is { } sent ? "Sent {0}".TranslateFormat(Day(sent))
            : r.DueDate.Date < today ? "Overdue".Translate()
            : "Due in {0} days".TranslateFormat((r.DueDate.Date - today).Days),
            r.SentOn != null, r.SentOn == null && r.DueDate.Date <= today.AddDays(GrantsPageViewModel.ReportWarningDays))).ToList();

        _snapshot = Snapshot();
    }

    private static string Day(DateTime date) => DateFormatService.Format(date);

    private static string PeriodName(Grant grant, GrantReport report) =>
        "{0}: {1} to {2}".TranslateFormat(report.Kind == GrantReportKind.Final ? "Final report".Translate() : "Interim report".Translate(),
            Day(report.PeriodStart), Day(report.PeriodEnd));

    private GrantReport? SelectedReport(Grant grant)
    {
        var reports = grant.Reports.OrderBy(r => r.PeriodEnd).ToList();
        return int.TryParse(Period?.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i < reports.Count ? reports[i] : null;
    }

    private (DateTime From, DateTime To) SelectedPeriod(Grant grant) =>
        SelectedReport(grant) is { } report ? (report.PeriodStart, report.PeriodEnd) : (grant.StartDate, grant.EndDate);

    private void FillBudget()
    {
        if (_editing is not { } grant || Data is not { } data)
        {
            BudgetRows = [];
            HasBudget = false;
            return;
        }
        var ledger = new NonprofitLedger(data);
        var (from, to) = SelectedPeriod(grant);
        var report = SelectedReport(grant);
        _notesReport = null;
        IsReportPeriod = report != null;
        ReportNotes = report == null ? string.Empty : _notes.TryGetValue(report, out var notes) ? notes : report.Explanation ?? string.Empty;
        _notesReport = report;
        var lines = ledger.BudgetAgainstActual(grant, from, to);
        BudgetRows = lines.Select(l => new GrantBudgetRow(l)).ToList();
        HasBudget = lines.Count > 0;
        var budget = lines.Sum(l => l.Budget);
        var toDate = lines.Sum(l => l.ToDate);
        BudgetTotal = CurrencyService.Format(budget);
        InPeriodTotal = CurrencyService.Format(lines.Sum(l => l.InPeriod));
        ToDateTotal = CurrencyService.Format(toDate);
        LeftTotal = CurrencyService.Format(budget - toDate);
        UsedTotal = budget == 0 ? "-" : (toDate / budget).ToString("0%", CultureInfo.CurrentCulture);
        var received = ledger.Received(grant, to);
        ReceivedText = CurrencyService.Format(received);
        SpentText = CurrencyService.Format(toDate);
        UnspentText = CurrencyService.Format(received - toDate);
        var over = lines.Where(l => l.Left < 0).ToList();
        BudgetNote = over.Count == 0
            ? string.Empty
            : "{0} is over its budget. Most funders ask for the reason in the report, and some for approval before moving money between lines.".TranslateFormat(string.Join(", ", over.Select(l => l.Label)));
    }

    private string Snapshot() => string.Join("|", Name, Funder?.Id, FunderReference, Fund?.Id, AmountText, StartDate, EndDate, StageIndex, DecisionExpected, Contact, Purpose,
        string.Join("|", _notes.Values));

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (Snapshot() != _snapshot && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Save()
    {
        if (Data is not { } data)
            return;
        NameError = string.IsNullOrWhiteSpace(Name) ? "Give the grant a name.".Translate() : string.Empty;
        if (NameError.Length > 0)
        {
            SelectedTab = DetailsTab;
            return;
        }

        var books = NonprofitHubViewModel.BooksOf(data);
        var grant = _editing ?? new Grant { Id = "GRT-" + (books.Grants.Count + 1).ToString("000", CultureInfo.InvariantCulture) };
        grant.Name = Name.Trim();
        grant.FunderId = Funder?.Id ?? string.Empty;
        grant.FunderReference = string.IsNullOrWhiteSpace(FunderReference) ? null : FunderReference.Trim();
        grant.FundId = Fund?.Id ?? string.Empty;
        grant.Amount = decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) ? amount : 0;
        grant.StartDate = StartDate?.Date ?? grant.StartDate;
        grant.EndDate = EndDate?.Date ?? grant.EndDate;
        grant.Stage = (GrantStage)StageIndex;
        grant.DecisionExpected = IsApplied ? DecisionExpected?.Date : null;
        grant.Contact = string.IsNullOrWhiteSpace(Contact) ? null : Contact.Trim();
        grant.Purpose = string.IsNullOrWhiteSpace(Purpose) ? null : Purpose.Trim();
        foreach (var (report, notes) in _notes)
            report.Explanation = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        if (_editing == null)
            books.Grants.Add(grant);

        IsOpen = false;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves the funder's financial report for the chosen period as a PDF.</summary>
    [RelayCommand]
    private async Task MakeReportAsync(GrantReportRow? row)
    {
        var grant = row?.Grant ?? _editing;
        if (grant == null || Data is not { } data)
            return;
        var report = row?.Report ?? SelectedReport(grant) ?? grant.Reports.OrderBy(r => r.PeriodEnd).FirstOrDefault(r => r.SentOn == null) ?? grant.Reports.LastOrDefault();
        if (report == null)
            return;
        // Notes typed but not saved yet still print, without changing the saved report.
        if (_notes.TryGetValue(report, out var notes))
            report = new GrantReport
            {
                Kind = report.Kind, PeriodStart = report.PeriodStart, PeriodEnd = report.PeriodEnd, DueDate = report.DueDate, SentOn = report.SentOn,
                Explanation = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim()
            };
        if (string.IsNullOrWhiteSpace(data.Settings.Company.Nonprofit?.SignatoryName))
        {
            SetupRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the grant report".Translate(),
                SuggestedFileName = GrantReportPdf.FileName(grant, report),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return;
            var issuer = ReceiptIssuer.From(data.Settings, NonprofitSignature.Load(data));
            var bytes = await Task.Run(() => GrantReportPdf.Render(issuer, new NonprofitLedger(data), grant, report, NonprofitPack.Today));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.GrantReport");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }
}

/// <summary>One budget line of a grant against what was spent on it.</summary>
public class GrantBudgetRow(GrantBudgetFigure figure)
{
    public string Label => figure.CategoryId == null ? "Not in the budget".Translate() : figure.Label;

    public string BudgetText => figure.CategoryId == null ? "-" : CurrencyService.Format(figure.Budget);

    public string InPeriodText => CurrencyService.Format(figure.InPeriod);

    public string ToDateText => CurrencyService.Format(figure.ToDate);

    public string LeftText => figure.CategoryId == null ? "-" : CurrencyService.Format(figure.Left);

    public string UsedText => figure.Used is { } used ? used.ToString("0%", CultureInfo.CurrentCulture) : "-";

    public double UsedPercent => figure.Used is { } used ? (double)Math.Min(1m, used) * 100 : 0;

    public bool IsOver => figure.Left < 0;

    public bool IsWithin => !IsOver;
}

public record GrantInstallmentRow(string DueText, string AmountText, string Condition, string StatusText, bool IsReceived)
{
    public bool IsExpected => !IsReceived;
}

public record GrantReportRow(Grant Grant, GrantReport Report, string Name, string Covers, string DueText, string StatusText, bool IsSent, bool IsDueSoon)
{
    public bool IsLater => !IsSent && !IsDueSoon;
}
