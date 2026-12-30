using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Payroll filings window for a company in South Africa: each month's EMP201, UIF declaration and SARS payment, the EMP501 reconciliations, and the COIDA Return of Earnings.</summary>
public partial class ZaPayrollFilingsModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly Func<CompanyData?> _company;
    private readonly Func<DateTime> _today;
    private readonly Func<DateTime, ZaPayrollRateTable?> _editionFor;
    private readonly List<int> _years = [];
    private bool _refreshing;

    public ZaPayrollFilingsModalViewModel() : this(null, null, null)
    {
    }

    /// <param name="company">The books to show, which tests give; null shows the open company's.</param>
    /// <param name="today">The day the window is for; null is today.</param>
    /// <param name="editionFor">The rates edition for a day; null uses the app's.</param>
    public ZaPayrollFilingsModalViewModel(Func<CompanyData?>? company, Func<DateTime>? today, Func<DateTime, ZaPayrollRateTable?>? editionFor)
    {
        _company = company ?? (() => App.CompanyManager?.CompanyData);
        _today = today ?? (() => DateTime.Today);
        _editionFor = editionFor ?? ZaPayrollRateService.Shared.GetForDate;
    }

    private DateTime Today => _today().Date;

    /// <summary>Opens the month's EMP201 window, with the first day of the month.</summary>
    public Action<DateTime>? OpenEmp201 { get; set; }

    /// <summary>Opens the month's UIF declaration window, with the first day of the month.</summary>
    public Action<DateTime>? OpenUifDeclaration { get; set; }

    /// <summary>Opens a reconciliation's EMP501 window, with the tax year and the period, "08" or "02".</summary>
    public Action<int, string>? OpenEmp501 { get; set; }

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonthlyTab), nameof(IsReconciliationTab), nameof(IsCoidaTab))]
    private int _tab;

    public bool IsMonthlyTab => Tab == 0;

    public bool IsReconciliationTab => Tab == 1;

    public bool IsCoidaTab => Tab == 2;

    public ObservableCollection<string> TaxYears { get; } = [];

    [ObservableProperty]
    private string? _taxYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    private int SelectedYear => TaxYears.IndexOf(TaxYear ?? string.Empty) is var index and >= 0 && index < _years.Count
        ? _years[index]
        : ZaTaxYear.For(Today);

    partial void OnTaxYearChanged(string? value)
    {
        if (!_refreshing && value != null)
            Refresh();
    }

    partial void OnTabChanged(int value) => StatusMessage = string.Empty;

    /// <summary>Opens on a tab and the tax year of last month, so in March it still shows the year just ended.</summary>
    /// <param name="tab">0 Monthly, 1 Reconciliation, 2 COIDA.</param>
    /// <param name="taxYear">The tax year to show instead, named by the year it ends, as a Due dates row gives it.</param>
    public void Open(int tab = 0, int? taxYear = null)
    {
        if (_company() is not { } data || !CraFormat.IsSouthAfrica(data.Settings.Company.Country))
            return;

        _refreshing = true;
        _years.Clear();
        TaxYears.Clear();
        int current = ZaTaxYear.For(Today.AddMonths(-1));
        int shown = taxYear ?? current;
        int first = ZaRuns(data).Select(r => ZaTaxYear.For(r.PayDate)).DefaultIfEmpty(current).Min();
        for (int year = Math.Max(Math.Max(current, ZaTaxYear.For(Today)), shown); year >= Math.Min(Math.Min(first, current), shown); year--)
        {
            _years.Add(year);
            TaxYears.Add(ZaTaxYear.Label(year));
        }

        TaxYear = TaxYears[_years.IndexOf(shown)];
        _refreshing = false;

        Tab = tab;
        StatusMessage = string.Empty;
        Refresh();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        Months.Clear();
        Reconciliations.Clear();
        Leavers.Clear();
        StatusMessage = string.Empty;
        OnPropertyChanged(nameof(HasNoMonths));
        OnPropertyChanged(nameof(HasNoLeavers));
    }

    /// <summary>Shows the books as they are now, after another window marked a return or recorded a payment.</summary>
    public void Refresh()
    {
        if (_company() is not { } data)
            return;

        int year = SelectedYear;
        FillMonthly(data, year);
        FillReconciliation(data, year);
        FillCoida(data, year);
    }

    #endregion

    #region Writing figures

    /// <summary>The pay runs with South African lines that went ahead, voided ones included.</summary>
    private static IEnumerable<PayRun> ZaRuns(CompanyData data) =>
        data.PayRuns.Where(r => r.Status != PayRunStatus.Draft && r.Lines.Any(l => l.Za != null));

    private static string Rand(decimal amount) => CurrencyInfo.FormatAmount(amount, "ZAR");

    /// <summary>A due day as the rows write it: 7 Jan.</summary>
    private static string DayMonth(DateTime date) => date.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>A day in full: 31 May 2027.</summary>
    private static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    private static string ShortDate(CompanyData data, DateTime date) => DateFormats.Format(date, data.Settings.Localization.DateFormat);

    #endregion
}
