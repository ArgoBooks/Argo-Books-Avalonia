using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Utilities;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Donation receipts page: a year's donors with the receipt each has been issued or is ready for, named and worded by the country's rules.</summary>
public partial class DonationReceiptsPageViewModel : SortablePageViewModelBase
{
    private readonly NonprofitHubViewModel? _hub;
    private readonly List<DonationReceiptDisplayItem> _all = [];
    private bool _refillingYears;

    public DonationReceiptsPageViewModel(NonprofitHubViewModel? hub = null)
    {
        _hub = hub;
        if (_hub != null)
            _hub.Changed += OnChanged;
    }

    public override void Cleanup()
    {
        base.Cleanup();
        if (_hub != null)
            _hub.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Load();

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => Load();

    public DonationReceiptsTableColumnWidths ColumnWidths => App.DonationReceiptsColumnWidths;

    public ObservableCollection<int> AvailableYears { get; } = [];

    [ObservableProperty]
    private int? _selectedYear;

    partial void OnSelectedYearChanged(int? value)
    {
        if (value.HasValue && !_refillingYears)
            Load();
    }

    public IReadOnlyList<string> StatusChoices { get; } =
        ["All donors".Translate(), "Ready".Translate(), "Issued".Translate(), "Needs attention".Translate()];

    [ObservableProperty]
    private int _statusIndex;

    partial void OnStatusIndexChanged(int value)
    {
        CurrentPage = 1;
        Filter();
    }

    private NonprofitRules _rules = NonprofitCountries.General;

    [ObservableProperty]
    private string _tableTitle = string.Empty;

    /// <summary>False where the document states only what was given, which hides the advantage and eligible columns.</summary>
    [ObservableProperty]
    private bool _showsEligible = true;

    [ObservableProperty]
    private bool _hasYearlyReport;

    [ObservableProperty]
    private string _yearlyReportTitle = string.Empty;

    [ObservableProperty]
    private string _yearlyReportDetail = string.Empty;

    [ObservableProperty]
    private string _yearlyReportButton = string.Empty;

    [ObservableProperty]
    private string _issueButtonText = string.Empty;

    [ObservableProperty]
    private string _receiptHeader = string.Empty;

    [ObservableProperty]
    private string _amountHeader = string.Empty;

    [ObservableProperty]
    private string _advantageHeader = string.Empty;

    [ObservableProperty]
    private string _eligibleHeader = string.Empty;

    [ObservableProperty]
    private string _issuedLabel = string.Empty;

    [ObservableProperty]
    private string _issuedText = string.Empty;

    [ObservableProperty]
    private string _issuedDetail = string.Empty;

    [ObservableProperty]
    private string _readyLabel = string.Empty;

    [ObservableProperty]
    private string _readyText = string.Empty;

    [ObservableProperty]
    private string _readyDetail = string.Empty;

    [ObservableProperty]
    private string _attentionLabel = string.Empty;

    [ObservableProperty]
    private string _attentionText = string.Empty;

    [ObservableProperty]
    private string _attentionDetail = string.Empty;

    [ObservableProperty]
    private string _giftsText = string.Empty;

    [ObservableProperty]
    private string _giftsDetail = string.Empty;

    [ObservableProperty]
    private bool _canIssue;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value) => DebounceSearch(() =>
    {
        CurrentPage = 1;
        Filter();
    });

    public BatchObservableCollection<DonationReceiptDisplayItem> Receipts { get; } = [];

    protected override void OnSortOrPageChanged() => Filter();

    /// <summary>Last year's receipts go out in January and February, so those months open on last year.</summary>
    public static int DefaultYear(DateTime today) => today.Month <= 2 ? today.Year - 1 : today.Year;

    public void Load()
    {
        _all.Clear();
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            Receipts.Clear();
            return;
        }

        var today = NonprofitPack.Today;
        RefillYears(data, today);
        var year = SelectedYear ?? DefaultYear(today);
        var t = LanguageServiceTranslationProvider.Instance;
        _rules = NonprofitCountries.For(data);
        var text = _rules.Text(t);
        var rows = DonationReceipts.For(data, year, t);
        _all.AddRange(rows
            .OrderBy(r => r.State switch { ReceiptState.MissingDetail => 0, ReceiptState.NotAllowed => 1, ReceiptState.Ready => 2, ReceiptState.Issued => 3, _ => 4 })
            .ThenBy(r => r.Receipt?.Number)
            .ThenBy(r => r.Donor.Name)
            .Select(r => new DonationReceiptDisplayItem(r, text)));

        TableTitle = text.PageTitle;
        ReceiptHeader = text.NumberHeader;
        AmountHeader = text.AmountHeader;
        AdvantageHeader = text.AdvantageHeader;
        EligibleHeader = text.EligibleHeader;
        ShowsEligible = _rules.HasEligibleAmount;
        ColumnWidths.SetColumnVisibility("Advantage", ShowsEligible);
        ColumnWidths.SetColumnVisibility("Eligible", ShowsEligible);

        var issued = rows.Where(r => r.State == ReceiptState.Issued).ToList();
        var ready = rows.Where(r => r.State == ReceiptState.Ready).ToList();
        var attention = rows.Where(r => r.NeedsAttention).ToList();
        var gifts = rows.SelectMany(r => r.Gifts).Distinct().ToList();

        IssuedLabel = text.IssuedLabel;
        IssuedText = issued.Count.ToString("N0", CultureInfo.CurrentCulture);
        IssuedDetail = string.Format(text.AmountFormat, CurrencyService.Format(issued.Sum(r => r.Eligible)));
        ReadyLabel = text.ReadyLabel;
        ReadyText = ready.Count.ToString("N0", CultureInfo.CurrentCulture);
        ReadyDetail = _rules.ReadyDetail(rows, amount => CurrencyService.Format(amount), t);
        AttentionLabel = "Needs attention".Translate();
        AttentionText = attention.Count.ToString("N0", CultureInfo.CurrentCulture);
        // The card has room for one reason, so it names the commonest.
        AttentionDetail = attention.Where(r => r.Problem != null).GroupBy(r => r.Problem!.CountFormat).MaxBy(g => g.Count()) is { } commonest
            ? string.Format(commonest.Key, commonest.Count())
            : "Nothing waiting".Translate();
        GiftsText = CurrencyService.Format(gifts.Sum(NonprofitLedger.AmountOf));
        GiftsDetail = "{0} gifts from {1} donors".TranslateFormat(gifts.Count.ToString("N0", CultureInfo.CurrentCulture),
            rows.Select(r => r.Donor.Id).Distinct().Count().ToString("N0", CultureInfo.CurrentCulture));

        CanIssue = ready.Count > 0;
        IssueButtonText = text.IssueButton;

        var report = _rules.YearlyReport(t);
        HasYearlyReport = report != null;
        if (report != null)
        {
            YearlyReportTitle = "{0} for {1} is due {2}".TranslateFormat(report.Name, year, DateFormatService.Format(report.DueDate(year)));
            YearlyReportDetail = report.Description;
            YearlyReportButton = "Export {0}".TranslateFormat(report.Name);
        }
        Filter();
    }

    private void RefillYears(CompanyData data, DateTime today)
    {
        var years = data.Revenues.Where(r => r.Gift != null).Select(r => r.Date.Year).Append(DefaultYear(today))
            .Distinct().OrderDescending().ToList();
        if (years.SequenceEqual(AvailableYears))
            return;
        var keep = SelectedYear ?? DefaultYear(today);
        _refillingYears = true;
        AvailableYears.Clear();
        foreach (var year in years)
            AvailableYears.Add(year);
        SelectedYear = years.Contains(keep) ? keep : DefaultYear(today);
        _refillingYears = false;
    }

    private void Filter()
    {
        IEnumerable<DonationReceiptDisplayItem> list = StatusIndex switch
        {
            1 => _all.Where(r => r.Row.State == ReceiptState.Ready),
            2 => _all.Where(r => r.Row.State == ReceiptState.Issued),
            3 => _all.Where(r => r.Row.NeedsAttention),
            _ => _all
        };
        var items = list.ToList();
        if (!string.IsNullOrWhiteSpace(SearchQuery))
            items = items.RankBySearch(SearchQuery, r => [r.DonorName, r.ReceiptText]).ToList();
        var (singular, plural) = _rules.RowNoun;
        Receipts.ReplaceAll(Paginate(items, singular, plural));
    }

    [RelayCommand]
    private void Issue() => _hub?.IssueReceipts.Open(SelectedYear ?? DefaultYear(NonprofitPack.Today));

    [RelayCommand]
    private void OpenSetup() => _hub?.Setup.Open();

    /// <summary>Saves the year's report to the tax authority as the file the authority takes.</summary>
    [RelayCommand]
    private async Task ExportYearlyReportAsync()
    {
        if (App.CompanyManager?.CompanyData is not { } data || App.DesktopMainWindow?.StorageProvider is not { } storage
            || _rules.YearlyReport(LanguageServiceTranslationProvider.Instance) is not { } report)
            return;
        try
        {
            var year = SelectedYear ?? DefaultYear(NonprofitPack.Today);
            var name = report.FileName(year);
            var extension = Path.GetExtension(name).TrimStart('.');
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export {0}".TranslateFormat(report.Name),
                SuggestedFileName = name,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(extension.ToUpperInvariant()) { Patterns = [$"*.{extension}"] }],
            });
            if (file == null)
                return;
            var bytes = await Task.Run(() => report.Export(data, year));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.YearlyReport");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }

    /// <summary>Saves the receipt or letter as the donor receives it.</summary>
    [RelayCommand]
    private async Task SavePdfAsync(DonationReceiptDisplayItem? item)
    {
        if (item == null || App.CompanyManager?.CompanyData is not { } data || App.DesktopMainWindow?.StorageProvider is not { } storage)
            return;
        try
        {
            var year = SelectedYear ?? DefaultYear(NonprofitPack.Today);
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = _rules.Text(LanguageServiceTranslationProvider.Instance).SaveTitle,
                SuggestedFileName = NonprofitDocuments.FileName(data, item.Row, year),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return;
            var bytes = await Task.Run(() => NonprofitDocuments.Receipt(data, item.Row, year, NonprofitSignature.Load(data), LanguageServiceTranslationProvider.Instance));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            App.AddNotification("Success".Translate(), "Saved {0}.".TranslateFormat(file.Name), NotificationType.Success);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.Receipt");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not save the PDF: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }
}

/// <summary>One donor's receipt or acknowledgment in the table.</summary>
public class DonationReceiptDisplayItem(ReceiptRow row, DonorDocumentText text)
{
    public ReceiptRow Row => row;

    public string DonorName => row.Donor.Name;

    public string DonorDetail => row.Kind switch
    {
        DonationReceiptKind.NonCash => "Gift of property".Translate(),
        _ when row.Problem?.Detail is { } detail => detail,
        _ when row.HasQuidProQuo => text.AdvantageKind,
        DonationReceiptKind.Annual => text.AnnualKind,
        _ => "Single gift".Translate()
    };

    public string ReceiptText => row.Receipt?.Number ?? "-";

    public string GiftsText => row.Gifts.Count.ToString(CultureInfo.CurrentCulture);

    public string AmountText => CurrencyService.Format(row.Amount);

    public string AdvantageText => row.Advantage == 0 ? "-" : CurrencyService.Format(row.Advantage);

    public string EligibleText => row.State == ReceiptState.NotAllowed ? "-" : CurrencyService.Format(row.Eligible);

    public string StatusText => row.State switch
    {
        ReceiptState.Issued when row.Receipt?.CancelledOn != null => "Cancelled".Translate(),
        ReceiptState.Issued => (row.Receipt?.Delivery == ReceiptDelivery.Mail ? "Mailed {0}" : "Emailed {0}")
            .TranslateFormat(DateFormatService.Format(row.Receipt?.SentOn ?? row.Receipt?.IssuedOn ?? DateTime.Today)),
        ReceiptState.Ready => text.ReadyStatus,
        _ when row.Problem is { } problem => problem.Status,
        _ => "Not required".Translate()
    };

    public bool IsIssued => row.State == ReceiptState.Issued;

    public bool IsReady => row.State == ReceiptState.Ready;

    public bool IsWarning => row.State == ReceiptState.MissingDetail;

    public bool IsDanger => row.State == ReceiptState.NotAllowed;

    public bool IsNeutral => row.State == ReceiptState.NotRequired;

    public bool CanView => row.State is ReceiptState.Issued or ReceiptState.Ready;
}
