using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Payroll filings window for a company in India: the monthly PF and ESI files, each quarter's Form 138, and the yearly statements and state returns.</summary>
public partial class IndiaPayrollFilingsModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<bool> _hasPremium;
    private readonly IndiaPayrollRateService _rates;
    private readonly bool _ownBooks;
    private readonly List<int> _years = [];
    private bool _refreshing;

    public IndiaPayrollFilingsModalViewModel() : this(null, null, null, null)
    {
    }

    /// <param name="company">The books to show, which the screens tool and tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="hasPremium">Whether the plan makes the files; null asks the app.</param>
    public IndiaPayrollFilingsModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<bool>? hasPremium, IndiaPayrollRateService? rates)
    {
        _ownBooks = company != null;
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _hasPremium = hasPremium ?? (() => App.HasPremiumFeatures);
        _rates = rates ?? IndiaPayrollRateService.Shared;
    }

    private DateTime Today => _today().Date;

    #region Window

    [ObservableProperty]
    private bool _isPayrollFilingsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilingsMonthlyTab), nameof(IsFilingsQuarterlyTab), nameof(IsFilingsYearlyTab), nameof(ShowsYearlyFilings), nameof(ShowsWorksheet))]
    private int _payrollFilingsTab;

    public bool IsFilingsMonthlyTab => PayrollFilingsTab == 0;

    public bool IsFilingsQuarterlyTab => PayrollFilingsTab == 1;

    public bool IsFilingsYearlyTab => PayrollFilingsTab == 2;

    public ObservableCollection<string> TaxYears { get; } = [];

    [ObservableProperty]
    private string? _payrollTaxYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    private int SelectedYear => TaxYears.IndexOf(PayrollTaxYear ?? string.Empty) is var index and >= 0 && index < _years.Count
        ? _years[index]
        : IndiaTaxYear.Start(Today).Year;

    partial void OnPayrollTaxYearChanged(string? value)
    {
        if (!_refreshing && value != null)
            Refresh();
    }

    partial void OnPayrollFilingsTabChanged(int value)
    {
        CloseWorksheet();
        StatusMessage = string.Empty;
    }

    /// <summary>Opens on the Monthly tab and the tax year of last month, so in April it still shows the year just ended.</summary>
    public void Open() => Open(0);

    public void Open(int tab)
    {
        if (_company() is not { } data || !IndiaCompany.Is(data))
            return;

        _refreshing = true;
        _years.Clear();
        TaxYears.Clear();
        int current = IndiaTaxYear.Start(Today.AddMonths(-1)).Year;
        int first = data.PayRuns.Where(r => r.Lines.Any(l => l.India != null)).Select(r => IndiaTaxYear.Start(r.PayDate).Year).DefaultIfEmpty(current).Min();
        for (int year = Math.Max(current, IndiaTaxYear.Start(Today).Year); year >= Math.Min(first, current); year--)
        {
            _years.Add(year);
            TaxYears.Add(Core.Services.Tds.TdsStatementWriter.TaxYearLabel(year));
        }

        PayrollTaxYear = TaxYears[_years.IndexOf(current)];
        _refreshing = false;

        PayrollFilingsTab = tab;
        StatusMessage = string.Empty;
        CancelFiled();
        CancelReturnFiled();
        CloseWorksheet();
        Refresh();
        IsPayrollFilingsOpen = true;
    }

    [RelayCommand]
    private void ClosePayrollFilings()
    {
        IsPayrollFilingsOpen = false;
        CancelFiled();
        CancelReturnFiled();
        CloseWorksheet();
    }

    private void Refresh()
    {
        if (_company() is not { } data)
            return;

        int year = SelectedYear;
        FillQuarterly(data, year);
        FillYearly(data, year);
    }

    #endregion

    #region Monthly

    /// <summary>The monthly PF and ESI files.</summary>
    public ObservableCollection<IndiaFilingMonth> FilingMonths { get; } = [];

    [ObservableProperty]
    private bool _isEcrPreviewOpen;

    [ObservableProperty]
    private bool _isEsiPreviewOpen;

    public IReadOnlyList<string> EcrPreview { get; } = [];

    public IReadOnlyList<string> EsiPreview { get; } = [];

    public string PfHowToFile { get; } = string.Empty;

    [RelayCommand]
    private void ToggleEcrPreview() => IsEcrPreviewOpen = !IsEcrPreviewOpen;

    [RelayCommand]
    private void ToggleEsiPreview() => IsEsiPreviewOpen = !IsEsiPreviewOpen;

    #endregion

    #region Saving files

    /// <summary>Asks where to save a file and writes it, telling the owner where it went.</summary>
    private async Task<bool> SaveAsync(string title, string fileName, string extension, string typeName, Func<byte[]> bytes, string errorContext)
    {
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return false;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = fileName,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }],
            });
            if (file == null)
                return false;
            byte[] content = await Task.Run(bytes);
            await File.WriteAllBytesAsync(file.Path.LocalPath, content);
            StatusMessage = "Saved {0}.".TranslateFormat(file.Name);
            return true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, errorContext);
            StatusMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
            return false;
        }
    }

    #endregion

    #region Changes

    /// <summary>Makes a change to the filing records with one undo step, then shows the result.</summary>
    private void Change(string description, Action<CompanyData> change)
    {
        if (_company() is not { } data)
            return;

        IndiaPayrollFilingRecords? before = data.IndiaPayrollFilings?.Copy();
        change(data);
        IndiaSalaryTdsReturns.Tidy(data);
        IndiaPayrollFilingRecords? after = data.IndiaPayrollFilings?.Copy();

        void Apply(IndiaPayrollFilingRecords? state)
        {
            data.IndiaPayrollFilings = state?.Copy();
            Changed();
            if (IsPayrollFilingsOpen)
                Refresh();
        }

        Changed();
        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Refresh();
    }

    private void Changed()
    {
        if (!_ownBooks)
            App.CompanyManager?.MarkAsChanged();
    }

    #endregion

    #region Writing figures

    private static string Amount(decimal amount) => IndiaTaxSummaryModalViewModel.Amount(amount);

    private static string Rupees(decimal amount) => IndiaTaxSummaryModalViewModel.Rupees(amount);

    private static string DocumentDate(DateTime date) => IndiaTaxSummaryModalViewModel.DocumentDate(date);

    /// <summary>A month with its year: December 2026.</summary>
    private static string MonthText(DateTime month) => $"{IndiaTaxSummaryModalViewModel.Show(DueText.Month(month))} {month.Year}";

    /// <summary>A quarter of the tax year: Oct–Dec.</summary>
    private static string QuarterName(DateTime start) => IndiaTaxSummaryModalViewModel.Show(DueText.Quarter(start));

    #endregion
}
