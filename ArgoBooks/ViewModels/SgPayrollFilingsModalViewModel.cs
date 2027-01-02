using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Payroll filings window for a Singapore company: each month's CPF EZPay submission and the year's IR8A for IRAS.</summary>
public partial class SgPayrollFilingsModalViewModel : ViewModelBase, ICompanyWindow
{
    private readonly SgPayrollRateService _rates;
    private readonly HttpMessageHandler? _templateHandler;
    private readonly List<int> _years = [];
    private bool _refreshing;

    /// <param name="templateHandler">What fetches IRAS's import template, which tests give; null uses the internet.</param>
    public SgPayrollFilingsModalViewModel(SgPayrollRateService? rates = null, DateTime? asOf = null, HttpMessageHandler? templateHandler = null)
    {
        _rates = rates ?? SgPayrollRateService.Shared;
        _templateHandler = templateHandler;
        AsOf = asOf;
    }

    /// <summary>The day the window counts as today, which picks the year it opens on and the dates filings start at.</summary>
    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    #region Window

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonthlyTab), nameof(IsYearEndTab), nameof(ShowsMonthly), nameof(ShowsTypedFigures), nameof(ShowsYearEnd), nameof(ShowsBenefits))]
    private int _tab;

    public bool IsMonthlyTab => Tab == 0;

    public bool IsYearEndTab => Tab == 1;

    public ObservableCollection<string> Years { get; } = [];

    [ObservableProperty]
    private string? _selectedYear;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusMessage))]
    private string _statusMessage = string.Empty;

    public bool HasStatusMessage => StatusMessage.Length > 0;

    /// <summary>The calendar year the window shows.</summary>
    public int Year => Years.IndexOf(SelectedYear ?? string.Empty) is var index and >= 0 && index < _years.Count ? _years[index] : Today.AddMonths(-1).Year;

    partial void OnSelectedYearChanged(string? value)
    {
        if (_refreshing || value == null)
            return;

        // The open forms belong to the year they were opened on, and saving them would write to the year just picked.
        CancelMonthSubmitted();
        CancelIr8aSubmitted();
        CancelBenefits();
        Refresh();
    }

    partial void OnTabChanged(int value)
    {
        StatusMessage = string.Empty;
        CloseTypedFigures();
        CloseBenefits();
    }

    /// <summary>Opens on the Monthly CPF tab and the year of last month, so in January it still shows the year just ended.</summary>
    public void Open() => Open(0);

    public void Open(int tab, int? year = null)
    {
        if (Data is not { } data)
            return;

        _refreshing = true;
        _years.Clear();
        Years.Clear();
        int current = Today.AddMonths(-1).Year;
        int first = PaidYears(data).DefaultIfEmpty(current).Min();
        for (int y = Math.Max(current, Today.Year); y >= Math.Min(first, current); y--)
        {
            _years.Add(y);
            Years.Add(y.ToString(CultureInfo.InvariantCulture));
        }

        int shown = year is { } wanted && _years.Contains(wanted) ? wanted : current;
        SelectedYear = Years[_years.IndexOf(shown)];
        _refreshing = false;

        Tab = tab;
        StatusMessage = string.Empty;
        CancelMonthSubmitted();
        CancelIr8aSubmitted();
        CloseTypedFigures();
        CloseBenefits();
        Refresh();
        IsOpen = true;
    }

    /// <summary>Opens from a Due dates row: an IR8A row on the Year end tab for its year, anything else on Monthly CPF.</summary>
    public void OpenFor(DueDateRow row)
    {
        const string ir8aPrefix = "payroll-sg:ir8a:";
        if (row.Id.StartsWith(ir8aPrefix, StringComparison.Ordinal)
            && int.TryParse(row.Id[ir8aPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int year))
        {
            Open(1, year);
            return;
        }

        Open(0);
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        CancelMonthSubmitted();
        CancelIr8aSubmitted();
        CloseTypedFigures();
        CloseBenefits();
    }

    public void CloseForCompanyChange() => Close();

    private void Refresh()
    {
        if (Data is not { } data)
            return;

        int year = Year;
        FillMonthly(data, year);
        FillYearEnd(data, year);
    }

    private static IEnumerable<int> PaidYears(CompanyData data) =>
        data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && r.Lines.Any(l => l.Sg != null))
            .SelectMany(r => r.Lines.Where(l => l.Sg != null).Select(l => SgRemittances.WageMonthOf(r, l).Year))
            .Concat(data.Employees.Where(e => e.Sg != null).SelectMany(e => e.Sg!.EarlierMonths.Select(m => m.Month.Year)));

    #endregion

    #region Changes

    /// <summary>Makes a change to the filing records with one undo step, then shows the result.</summary>
    private void Change(string description, Action<CompanyData> change)
    {
        if (Data is not { } data)
            return;

        SgPayrollFilingRecords? before = data.SgPayrollFilings?.Copy();
        change(data);
        if (data.SgPayrollFilings?.IsEmpty == true)
            data.SgPayrollFilings = null;
        SgPayrollFilingRecords? after = data.SgPayrollFilings?.Copy();

        void Apply(SgPayrollFilingRecords? state)
        {
            data.SgPayrollFilings = state?.Copy();
            Changed();
        }

        HistoryFields.Note(HistoryFields.SgFilingChanges(before, after));
        App.UndoRedoManager.RecordAction(new DelegateAction(description, () => Apply(before), () => Apply(after)));
        Changed();
    }

    private void Changed()
    {
        App.CompanyManager?.MarkAsChanged();
        if (IsOpen)
            Refresh();
        App.SgPayrollHub?.RaiseChanged();
    }

    #endregion

    #region Writing figures

    private static string Amount(decimal amount) => SgRemittanceModalViewModel.Amount(amount);

    private static string Dollars(decimal amount) => SgRemittanceModalViewModel.Dollars(amount);

    /// <summary>An IR8A box: whole dollars, as IRAS takes them.</summary>
    private static string Whole(decimal amount) => amount.ToString("#,0", CultureInfo.InvariantCulture);

    private static string ShortDate(DateTime date) => SgRemittanceModalViewModel.ShortDate(date);

    private static string LongDate(DateTime date) => SgRemittanceModalViewModel.LongDate(date);

    private static string MonthText(DateTime month) => SgRemittanceModalViewModel.MonthText(month);

    #endregion
}
