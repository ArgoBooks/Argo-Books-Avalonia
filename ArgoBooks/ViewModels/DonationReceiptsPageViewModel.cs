using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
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
        Plan.Dispose();
        if (_hub != null)
            _hub.Changed -= OnChanged;
    }

    public NonprofitPlan Plan { get; } = new();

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
        var rows = DonationReceipts.For(data, year, t, amount => CurrencyService.Format(amount));
        _all.AddRange(rows
            .OrderBy(r => r.State switch { ReceiptState.MissingDetail => 0, ReceiptState.NotAllowed => 1, ReceiptState.Ready => 2, ReceiptState.Issued => 3, ReceiptState.Cancelled => 5, _ => 4 })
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
        var ledger = new NonprofitLedger(data);
        GiftsText = CurrencyService.Format(gifts.Sum(ledger.GiftAmount));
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
    private void Issue()
    {
        if (NonprofitPlan.Allows())
            _hub?.IssueReceipts.Open(SelectedYear ?? DefaultYear(NonprofitPack.Today));
    }

    [RelayCommand]
    private void OpenSetup()
    {
        if (NonprofitPlan.Allows())
            _hub?.Setup.Open();
    }

    private int Year => SelectedYear ?? DefaultYear(NonprofitPack.Today);

    /// <summary>Emails an issued receipt to the donor, such as one that didn't go the first time.</summary>
    [RelayCommand]
    private async Task EmailAsync(DonationReceiptDisplayItem? item)
    {
        if (item?.Row.Receipt is not { } receipt || App.CompanyManager?.CompanyData is not { } data || !NonprofitPlan.Allows())
            return;
        try
        {
            IsLoadingRecords = true;
            var pdf = await Task.Run(() => NonprofitReceiptFiles.CopyOf(data, item.Row, Year));
            using var client = NonprofitReceiptFiles.NewClient();
            var (error, _) = await NonprofitReceiptFiles.EmailAsync(client, data, item.Row, receipt, pdf, NonprofitDocuments.FileName(data, item.Row, Year),
                NonprofitReceiptFiles.EmailFor(data, Year));
            if (error != null)
            {
                await App.ShowErrorDialogAsync("Not sent".Translate(), "{0} was not emailed: {1}".TranslateFormat(receipt.Number, error));
                return;
            }
            receipt.SentOn = NonprofitPack.Today;
            receipt.Delivery = ReceiptDelivery.Email;
            App.CompanyManager.MarkChangedWithoutUndo();
            App.AddNotification("Success".Translate(), "Emailed {0} to {1}.".TranslateFormat(receipt.Number, item.Row.Donor.Name), NotificationType.Success);
            Load();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.EmailReceipt");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not email the receipt: {0}".TranslateFormat(ErrorText.For(ex)));
        }
        finally
        {
            IsLoadingRecords = false;
        }
    }

    /// <summary>Cancels a receipt with a mistake on it, keeping its number and a stamped copy, and issues its replacement under a new number.</summary>
    [RelayCommand]
    private async Task CancelAndReplaceAsync(DonationReceiptDisplayItem? item)
    {
        if (item?.Row.Receipt is not { } receipt || item.Row.State != ReceiptState.Issued || App.CompanyManager?.CompanyData is not { } data
            || App.CompanyManager is not { } manager || !NonprofitPlan.Allows())
            return;
        if (App.ConfirmationDialog is not { } dialog)
            return;
        var answer = await dialog.ShowAsync(new ConfirmationDialogOptions
        {
            Title = "Cancel {0} and issue a replacement?".TranslateFormat(receipt.Number),
            Message = "The cancelled one keeps its number and a copy stamped Cancelled stays with your books. The replacement gets the next number, says which one it replaces, and goes to the donor the same way. Ask the donor to destroy the first copy.".Translate(),
            PrimaryButtonText = "Cancel and replace".Translate(),
            CancelButtonText = "Keep it".Translate(),
            IsPrimaryDestructive = true
        });
        if (answer != ConfirmationResult.Primary || !ReceiptIssuing.TryStart())
            return;

        var today = NonprofitPack.Today;
        var year = Year;
        try
        {
            IsLoadingRecords = true;
            var original = await Task.Run(() => NonprofitReceiptFiles.CopyOf(data, item.Row, year));
            var stamped = await Task.Run(() => NonprofitIssuing.MarkCancelled(original, "Cancelled".Translate()));
            await manager.WriteCompanyFilesAsync([(NonprofitIssuing.StoredName(receipt.Number), stamped)], NonprofitIssuing.Folder);
            NonprofitIssuing.Cancel(receipt, today);
            manager.MarkChangedWithoutUndo();
            var saved = await NonprofitReceiptFiles.SaveBooksAsync();

            var gifts = receipt.RevenueIds.ToHashSet();
            var t = LanguageServiceTranslationProvider.Instance;
            var replacement = DonationReceipts.For(data, year, t, amount => CurrencyService.Format(amount))
                .FirstOrDefault(r => r.State == ReceiptState.Ready && r.Donor.Id == receipt.DonorId && r.Gifts.Any(g => gifts.Contains(g.Id)));
            if (replacement == null)
            {
                App.AddNotification("Cancelled".Translate(),
                    "{0} is cancelled. Its replacement is ready to issue once the donor's gifts are sorted.".TranslateFormat(receipt.Number), NotificationType.Info);
                return;
            }

            var signature = NonprofitSignature.Load(data);
            var documents = await Task.Run(() => NonprofitIssuing.Prepare(data, [replacement], year, today, signature, t));
            await manager.WriteCompanyFilesAsync(documents.Select(d => (NonprofitIssuing.StoredName(d.Receipt.Number), d.Pdf)).ToList(), NonprofitIssuing.Folder);
            NonprofitIssuing.Record(data, documents);
            manager.MarkChangedWithoutUndo();
            saved = await NonprofitReceiptFiles.SaveBooksAsync() && saved;
            var document = documents[0];
            Load();

            if (document.Receipt.Delivery == ReceiptDelivery.Email && !saved)
                await App.ShowErrorDialogAsync("Not sent".Translate(),
                    "{0} replaces {1}, but was not emailed until the company file is saved. Save it, then email it from its row.".TranslateFormat(
                        document.Receipt.Number, receipt.Number));
            else if (document.Receipt.Delivery == ReceiptDelivery.Email)
            {
                using var client = NonprofitReceiptFiles.NewClient();
                var (error, _) = await NonprofitReceiptFiles.EmailAsync(client, data, document.Row, document.Receipt, document.Pdf, document.FileName,
                    NonprofitReceiptFiles.EmailFor(data, year));
                if (error == null)
                {
                    document.Receipt.SentOn = NonprofitPack.Today;
                    manager.MarkChangedWithoutUndo();
                    App.AddNotification("Success".Translate(), "{0} replaces {1} and was emailed to {2}.".TranslateFormat(document.Receipt.Number, receipt.Number,
                        replacement.Donor.Name), NotificationType.Success);
                }
                else
                    await App.ShowErrorDialogAsync("Not sent".Translate(),
                        "{0} replaces {1}, but was not emailed: {2}. Email it again from its row.".TranslateFormat(document.Receipt.Number, receipt.Number, error));
            }
            else
            {
                App.AddNotification("Success".Translate(), "{0} replaces {1}. Save it to print and mail.".TranslateFormat(document.Receipt.Number, receipt.Number),
                    NotificationType.Success);
                Load();
                if (Receipts.FirstOrDefault(r => r.Row.Receipt == document.Receipt) is { } row)
                    await SavePdfAsync(row);
            }
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Nonprofit.CancelReceipt");
            await App.ShowErrorDialogAsync("Error".Translate(), "Could not finish: {0}".TranslateFormat(ErrorText.For(ex)));
        }
        finally
        {
            ReceiptIssuing.Finish();
            IsLoadingRecords = false;
            Load();
        }
    }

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
            var year = Year;
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = _rules.Text(LanguageServiceTranslationProvider.Instance).SaveTitle,
                SuggestedFileName = NonprofitDocuments.FileName(data, item.Row, year),
                DefaultExtension = "pdf",
                FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }],
            });
            if (file == null)
                return;
            var bytes = await Task.Run(() => NonprofitReceiptFiles.CopyOf(data, item.Row, year));
            await File.WriteAllBytesAsync(file.Path.LocalPath, bytes);
            // A receipt going by post counts as sent once it is saved to print.
            if (item.Row is { State: ReceiptState.Issued, Receipt: { Delivery: ReceiptDelivery.Mail, SentOn: null } mailed })
            {
                mailed.SentOn = NonprofitPack.Today;
                App.CompanyManager?.MarkChangedWithoutUndo();
                Load();
            }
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
        ReceiptState.Cancelled => "Cancelled {0}".TranslateFormat(DateFormatService.Format(row.Receipt?.CancelledOn ?? DateTime.Today)),
        ReceiptState.Issued when row.Receipt?.SentOn == null => row.Receipt?.Delivery == ReceiptDelivery.Mail ? "To print and mail".Translate() : "Not sent".Translate(),
        ReceiptState.Issued => (row.Receipt?.Delivery == ReceiptDelivery.Mail ? "Mailed {0}" : "Emailed {0}")
            .TranslateFormat(DateFormatService.Format(row.Receipt?.SentOn ?? DateTime.Today)),
        ReceiptState.Ready => text.ReadyStatus,
        _ when row.Problem is { } problem => problem.Status,
        _ => "Not required".Translate()
    };

    public bool IsIssued => row.State == ReceiptState.Issued && row.Receipt?.SentOn != null;

    public bool IsUnsent => row.State == ReceiptState.Issued && row.Receipt?.SentOn == null;

    public bool CanEmail => row.State == ReceiptState.Issued && !string.IsNullOrWhiteSpace(row.Donor.Email);

    public bool CanCancel => row.State == ReceiptState.Issued;

    public string EmailTip => row.Receipt?.SentOn != null && row.Receipt.Delivery == ReceiptDelivery.Email ? "Email again".Translate() : "Email".Translate();

    public bool IsReady => row.State == ReceiptState.Ready;

    public bool IsWarning => row.State == ReceiptState.MissingDetail || IsUnsent;

    public bool IsDanger => row.State == ReceiptState.NotAllowed;

    public bool IsNeutral => row.State == ReceiptState.NotRequired;

    public bool CanView => row.State is ReceiptState.Issued or ReceiptState.Ready or ReceiptState.Cancelled;
}
