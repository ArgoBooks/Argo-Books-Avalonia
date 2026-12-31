using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public sealed record PohodaBooksOption(PohodaBooks Books, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The stretch of the financial year the file covers: the whole year, or the month or quarter of one VAT return.</summary>
public sealed record PohodaPeriodOption(DateTime Start, DateTime End, string Label, bool WholeYear)
{
    public override string ToString() => Label;
}

/// <summary>One kind of record the file can carry, with how many the file holds.</summary>
public sealed partial class PohodaPartRow(PohodaParts part, string name, string pohodaName, int count, Action changed) : ObservableObject
{
    public PohodaParts Part { get; } = part;

    public string Name { get; } = name;

    /// <summary>The POHODA agenda the records land in, in Czech as the accountant sees it.</summary>
    public string PohodaName { get; } = pohodaName;

    public int Count { get; } = count;

    public string CountText { get; } = count.ToString("N0");

    [ObservableProperty]
    private bool _isIncluded = count > 0;

    partial void OnIsIncludedChanged(bool value) => changed();
}

/// <summary>POHODA export: a Czech business's invoices, expenses, bank movements and contacts for a year or a VAT period, as one XML file its accountant imports into POHODA.</summary>
public partial class PohodaExportModalViewModel : ViewModelBase
{
    private readonly Func<DateTime> _today;
    private bool _loading;
    private PohodaExport? _export;
    private string? _ico;

    public PohodaExportModalViewModel() : this(null)
    {
    }

    public PohodaExportModalViewModel(Func<DateTime>? today)
    {
        _today = today ?? (() => DateTime.Today);
    }

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ExportYearOption> Years { get; } = [];

    [ObservableProperty]
    private ExportYearOption? _selectedYear;

    public ObservableCollection<PohodaPeriodOption> Periods { get; } = [];

    [ObservableProperty]
    private PohodaPeriodOption? _selectedPeriod;

    public IReadOnlyList<PohodaBooksOption> BooksOptions { get; } =
    [
        new(PohodaBooks.TaxRecords, "Tax records (daňová evidence)".Translate()),
        new(PohodaBooks.DoubleEntry, "Double-entry accounts (účetnictví)".Translate())
    ];

    [ObservableProperty]
    private PohodaBooksOption? _selectedBooks;

    public ObservableCollection<PohodaPartRow> Parts { get; } = [];

    [ObservableProperty]
    private bool _isVatPayer;

    [ObservableProperty]
    private string _companyLine = string.Empty;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private string? _noticeMessage;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CloseCommand))]
    private bool _isSaving;

    private static AccountantExportSettings? Settings() =>
        App.CompanyManager?.CompanyData is { } data ? data.Settings.AccountantExports ??= new AccountantExportSettings() : null;

    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        _loading = true;
        var today = _today();
        var years = AccountantExportAvailability.FinancialYears(data, today);
        Years.Clear();
        foreach (var option in ExportYearOption.For(data, years))
            Years.Add(option);
        var initial = AccountantExportAvailability.DefaultYear(years, data, today);
        SelectedYear = Years.FirstOrDefault(y => y.YearEnding == initial) ?? Years.FirstOrDefault();
        var books = data.Settings.AccountantExports?.PohodaBooks ?? PohodaBooks.TaxRecords;
        SelectedBooks = BooksOptions.First(b => b.Books == books);
        IsVatPayer = CzechIds.IsVatPayer(data);
        FillPeriods(data);
        _loading = false;

        ErrorMessage = null;
        StatusMessage = null;
        Load(data);
        IsOpen = true;
    }

    partial void OnSelectedYearChanged(ExportYearOption? value)
    {
        if (_loading || App.CompanyManager?.CompanyData is not { } data)
            return;
        _loading = true;
        FillPeriods(data);
        _loading = false;
        Load(data);
    }

    partial void OnSelectedPeriodChanged(PohodaPeriodOption? value)
    {
        if (!_loading && App.CompanyManager?.CompanyData is { } data)
            Load(data);
    }

    partial void OnSelectedBooksChanged(PohodaBooksOption? value)
    {
        if (_loading || value == null || Settings() is not { } settings || settings.PohodaBooks == value.Books)
            return;
        settings.PohodaBooks = value.Books;
        App.CompanyManager?.MarkAsChanged();
    }

    private bool CanClose() => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanClose))]
    private void Close() => IsOpen = false;

    /// <summary>The whole year, then for a VAT payer each month or quarter of its VAT returns, so the file can match one return.</summary>
    private void FillPeriods(CompanyData data)
    {
        Periods.Clear();
        if (SelectedYear == null)
        {
            SelectedPeriod = null;
            return;
        }

        var (start, end) = FinancialYear.For(data).Ending(SelectedYear.YearEnding);
        Periods.Add(new PohodaPeriodOption(start, end, "Whole year".Translate(), WholeYear: true));
        if (IsVatPayer)
        {
            var (frequency, periods) = PohodaPeriods.ReturnPeriods(data, start, end);
            foreach (var period in periods)
                Periods.Add(new PohodaPeriodOption(period.Start, period.End, SalesTaxPeriods.NameOf(period, frequency), WholeYear: false));
        }

        SelectedPeriod = Periods[0];
    }

    private void Load(CompanyData data)
    {
        Parts.Clear();
        SummaryText = string.Empty;
        _export = null;
        IsVatPayer = CzechIds.IsVatPayer(data);

        var ico = CzechIds.CleanIco(data.Settings.Company.Czech?.Ico);
        _ico = ico.Length == 8 ? ico : null;
        CompanyLine = _ico != null ? "For the books of IČO {0}".TranslateFormat(_ico) : string.Empty;

        if (SelectedPeriod is not { } period)
        {
            NoticeMessage = null;
            SaveCommand.NotifyCanExecuteChanged();
            return;
        }

        _export = PohodaExportBuilder.Build(data, period.Start, period.End);
        NoticeMessage = _ico == null
            ? "Add your IČO in Edit Company first. POHODA only imports the file into the company with the same IČO.".Translate()
            : _export.WaitingForRates > 0
                ? "{0} records are waiting for an exchange rate and are left out. Connect to the internet and open this again.".TranslateFormat(_export.WaitingForRates)
                : null;

        Parts.Add(new PohodaPartRow(PohodaParts.IssuedInvoices, "Invoices you issued".Translate(), "Vydané faktury", _export.Issued.Count, ShowSummary));
        Parts.Add(new PohodaPartRow(PohodaParts.ReceivedInvoices, "Expenses, as received invoices".Translate(), "Přijaté faktury", _export.Received.Count, ShowSummary));
        Parts.Add(new PohodaPartRow(PohodaParts.Bank, "Payments in and out of the bank".Translate(), "Banka", _export.Movements.Count, ShowSummary));
        Parts.Add(new PohodaPartRow(PohodaParts.Contacts, "Customers and suppliers".Translate(), "Adresář", _export.Contacts.Count, ShowSummary));
        ShowSummary();
    }

    private PohodaParts IncludedParts() =>
        Parts.Where(p => p.IsIncluded).Aggregate(PohodaParts.None, (parts, row) => parts | row.Part);

    private void ShowSummary()
    {
        var records = _export?.Count(IncludedParts()) ?? 0;
        SummaryText = records == 0
            ? string.Empty
            : "{0} records in one POHODA XML file.".TranslateFormat(records.ToString("N0"));
        StatusMessage = null;
        SaveCommand.NotifyCanExecuteChanged();
    }

    private bool CanSave() => !IsSaving && _ico != null && _export != null && _export.Count(IncludedParts()) > 0;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;
        if (_export is not { } export || _ico is not { } ico || SelectedPeriod is not { } period || SelectedYear is not { } year)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        var company = SafeFileName.Create(App.CompanyManager?.CurrentCompanyName, "Company");
        var label = period.WholeYear ? year.YearEnding.ToString() : SafeFileName.Create(period.Label, year.YearEnding.ToString());
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save POHODA File".Translate(),
            SuggestedFileName = $"{company} POHODA {label}{PohodaXml.Extension}",
            DefaultExtension = "xml",
            FileTypeChoices = [new FilePickerFileType("POHODA XML") { Patterns = ["*" + PohodaXml.Extension] }]
        });
        if (file == null)
            return;

        var books = SelectedBooks?.Books ?? PohodaBooks.TaxRecords;
        var parts = IncludedParts();
        IsSaving = true;
        try
        {
            var path = file.Path.LocalPath;
            await Task.Run(() =>
            {
                using var stream = File.Create(path);
                PohodaXml.Write(stream, export, ico, books, parts, period.Start, period.End);
            });
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "pohoda");
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "PohodaExport.Save");
            ErrorMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsSaving = false;
        }
    }
}
