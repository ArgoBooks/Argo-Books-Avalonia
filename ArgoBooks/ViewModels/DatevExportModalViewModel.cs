using System.Collections.ObjectModel;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A DATEV account in an account picker; the one with no number lets the owner type their adviser's own account.</summary>
public sealed record DatevAccountOption(string? Number, string Label)
{
    public bool IsOther => Number == null;

    public override string ToString() => Label;
}

/// <summary>A DATEV chart in the chart picker.</summary>
public sealed record DatevChartOption(DatevChart Chart, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One account of the books and the DATEV account its bookings go to.</summary>
public partial class DatevAccountRow : ObservableObject
{
    private readonly Action<DatevAccountRow> _changed;
    private bool _ready;

    public DatevAccountRow(string key, string name, IReadOnlyList<DatevAccountOption> choices, string number, Action<DatevAccountRow> changed)
    {
        Key = key;
        Name = name;
        Choices = choices;
        _changed = changed;
        _selected = choices.FirstOrDefault(c => c.Number == number) ?? choices.First(c => c.IsOther);
        _customNumber = _selected.IsOther ? number : string.Empty;
        _ready = true;
    }

    public string Key { get; }

    public string Name { get; }

    public IReadOnlyList<DatevAccountOption> Choices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    private DatevAccountOption _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CustomNumberError))]
    private string _customNumber;

    public bool IsCustom => Selected.IsOther;

    public string? CustomNumberError => IsCustom && !DatevCharts.IsValidNumber(CustomNumber.Trim())
        ? "Enter an account number of up to 4 digits.".Translate()
        : null;

    /// <summary>The account the bookings use, or null while a typed number is not valid.</summary>
    public string? Number => IsCustom ? DatevCharts.IsValidNumber(CustomNumber.Trim()) ? CustomNumber.Trim() : null : Selected.Number;

    partial void OnSelectedChanged(DatevAccountOption value)
    {
        OnPropertyChanged(nameof(CustomNumberError));
        if (_ready)
            _changed(this);
    }

    partial void OnCustomNumberChanged(string value)
    {
        if (_ready)
            _changed(this);
    }
}

/// <summary>DATEV export: a German business's bookings, customers and suppliers for a year, as the files its tax adviser imports into DATEV.</summary>
public partial class DatevExportModalViewModel : ViewModelBase
{
    private bool _loading;
    private DatevExport? _export;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ExportYearOption> Years { get; } = [];

    [ObservableProperty]
    private ExportYearOption? _selectedYear;

    public IReadOnlyList<DatevChartOption> Charts { get; } =
    [
        new(DatevChart.Skr03, "SKR 03"),
        new(DatevChart.Skr04, "SKR 04")
    ];

    [ObservableProperty]
    private DatevChartOption? _selectedChart;

    [ObservableProperty]
    private string _adviserNumber = string.Empty;

    [ObservableProperty]
    private string _clientNumber = string.Empty;

    [ObservableProperty]
    private string? _adviserNumberError;

    [ObservableProperty]
    private string? _clientNumberError;

    public ObservableCollection<DatevAccountRow> Rows { get; } = [];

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

    partial void OnSelectedYearChanged(ExportYearOption? value)
    {
        if (!_loading)
            Load();
    }

    partial void OnSelectedChartChanged(DatevChartOption? value)
    {
        if (_loading || value == null || Settings() is not { } settings)
            return;
        settings.DatevChart = value.Chart;
        App.CompanyManager?.MarkAsChanged();
        Load();
    }

    partial void OnAdviserNumberChanged(string value) => AdviserNumberError = null;

    partial void OnClientNumberChanged(string value) => ClientNumberError = null;

    private static AccountantExportSettings? Settings() =>
        App.CompanyManager?.CompanyData is { } data ? data.Settings.AccountantExports ??= new AccountantExportSettings() : null;

    public void Open()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;

        _loading = true;
        var saved = data.Settings.AccountantExports;
        var years = AccountantExportAvailability.FinancialYears(data, DateTime.Today);
        Years.Clear();
        foreach (var option in ExportYearOption.For(data, years))
            Years.Add(option);
        var initial = AccountantExportAvailability.DefaultYear(years, data, DateTime.Today);
        SelectedYear = Years.FirstOrDefault(y => y.YearEnding == initial) ?? Years.FirstOrDefault();
        SelectedChart = Charts.First(c => c.Chart == (saved?.DatevChart ?? DatevChart.Skr03));
        AdviserNumber = saved?.DatevAdviserNumber ?? string.Empty;
        ClientNumber = saved?.DatevClientNumber ?? string.Empty;
        _loading = false;

        AdviserNumberError = null;
        ClientNumberError = null;
        ErrorMessage = null;
        StatusMessage = null;
        Load();
        IsOpen = true;
    }

    private bool CanRun() => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Close() => IsOpen = false;

    private (DateTime Start, DateTime End)? Period()
    {
        var data = App.CompanyManager?.CompanyData;
        return data == null || SelectedYear == null ? null : FinancialYear.For(data).Ending(SelectedYear.YearEnding);
    }

    private void Load()
    {
        Rows.Clear();
        NoticeMessage = null;
        SummaryText = string.Empty;
        _export = null;

        var data = App.CompanyManager?.CompanyData;
        if (data == null || Period() is not { } period || SelectedChart == null)
            return;

        var chart = SelectedChart.Chart;
        _export = new DatevBookingBuilder(data, period.Start, period.End, chart, data.Settings.AccountantExports?.AccountsFor(chart)).Build();
        var choices = DatevCharts.AccountsOf(chart)
            .OrderBy(a => a.Number, StringComparer.Ordinal)
            .Select(a => new DatevAccountOption(a.Number, $"{a.Number} {a.Name}"))
            .Append(new DatevAccountOption(null, "Another account number".Translate()))
            .ToList();
        foreach (var account in _export.Accounts)
            Rows.Add(new DatevAccountRow(account.Key, AccountLabel(account), choices, account.Number, OnAccountChanged));

        ShowSummary();
    }

    private void ShowSummary()
    {
        if (_export == null)
            return;
        if (_export.Bookings.Count == 0)
        {
            NoticeMessage = "Nothing was recorded in this year, so there is nothing to export. Choose another year.".Translate();
            SummaryText = string.Empty;
            return;
        }

        var months = _export.Bookings.Select(b => (b.Date.Year, b.Date.Month)).Distinct().Count();
        SummaryText = "{0} bookings in {1} monthly files, and {2} customers and suppliers.".TranslateFormat(
            _export.Bookings.Count, months, _export.Contacts.Count);
        NoticeMessage = _export.WaitingForRates > 0
            ? "{0} records are waiting for an exchange rate and are left out. Connect to the internet and open this again.".TranslateFormat(_export.WaitingForRates)
            : null;
    }

    private void OnAccountChanged(DatevAccountRow row)
    {
        if (row.Number is not { } number || Settings() is not { } settings || SelectedChart == null)
            return;

        var chart = SelectedChart.Chart;
        var picks = settings.AccountsFor(chart);
        var name = _export?.Accounts.FirstOrDefault(a => a.Key == row.Key)?.Name ?? row.Name;
        if (number == DatevCharts.DefaultFor(chart, row.Key, name))
            picks.Remove(row.Key);
        else
            picks[row.Key] = number;
        App.CompanyManager?.MarkAsChanged();
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;
        var data = App.CompanyManager?.CompanyData;
        if (data == null || Period() is not { } period || Settings() is not { } settings)
            return;

        var adviser = AdviserNumber.Trim();
        var client = ClientNumber.Trim();
        AdviserNumberError = DatevClient.IsAdviserNumber(adviser) ? null : "Enter the adviser number your tax adviser gave you, from 1001 to 9999999.".Translate();
        ClientNumberError = DatevClient.IsClientNumber(client) ? null : "Enter your client number at the tax adviser, from 1 to 99999.".Translate();
        if (AdviserNumberError != null || ClientNumberError != null)
            return;
        if (Rows.Any(r => r.Number == null))
        {
            ErrorMessage = "Fix the account numbers marked above.".Translate();
            return;
        }
        if (_export == null || _export.Bookings.Count == 0)
            return;

        settings.DatevAdviserNumber = adviser;
        settings.DatevClientNumber = client;
        App.CompanyManager?.MarkAsChanged();

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        var company = SafeFileName.Create(App.CompanyManager?.CurrentCompanyName, "Company");
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save DATEV Files".Translate(),
            SuggestedFileName = $"{company} DATEV {SelectedYear?.YearEnding}.zip",
            DefaultExtension = "zip",
            FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }]
        });
        if (file == null)
            return;

        IsSaving = true;
        try
        {
            var path = file.Path.LocalPath;
            await Task.Run(() =>
            {
                var (files, _) = DatevPackage.Build(data, period.Start, period.End, settings, DateTime.Now);
                using var stream = File.Create(path);
                DatevPackage.WriteZip(stream, files);
            });
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "datev");
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "DatevExport.Save");
            ErrorMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsSaving = false;
        }
    }

    private static string AccountLabel(DatevAccountUse account) => account.Key switch
    {
        DatevAccountKeys.Bank => "Bank".Translate(),
        DatevAccountKeys.StockPurchases => "Stock bought for resale".Translate(),
        DatevAccountKeys.AssetPurchases => "Assets bought".Translate(),
        DatevAccountKeys.AssetSales => "Assets sold".Translate(),
        DatevAccountKeys.SalesTaxPayments => "Sales tax paid to the tax office".Translate(),
        DatevAccountKeys.Refunds => "Refunds".Translate(),
        DatevAccountKeys.BadDebts => "Bad debts".Translate(),
        DatevAccountKeys.OwnerContributions => "Owner money in".Translate(),
        DatevAccountKeys.OwnerDraws => "Owner money out".Translate(),
        DatevAccountKeys.Loans => "Loans".Translate(),
        BookAccountKeys.RevenuePrefix => "Sales with no category".Translate(),
        BookAccountKeys.ExpensePrefix => "Expenses with no category".Translate(),
        _ => account.Name
    };
}
