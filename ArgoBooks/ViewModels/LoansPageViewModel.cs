using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Helpers;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Loans page, which lists what the business owes and lets payments be recorded.
/// </summary>
public partial class LoansPageViewModel : SortablePageViewModelBase
{
    private readonly LoanModalsViewModel? _modals;

    /// <summary>Column widths manager for the table (shared across page navigations).</summary>
    public LoansTableColumnWidths ColumnWidths => App.LoansColumnWidths;

    #region Column Visibility

    private static readonly ColumnVisibilityDefaults ColumnDefaults = new("Loans", new Dictionary<string, bool>
    {
        ["Id"] = true,
        ["Name"] = true,
        ["Lender"] = true,
        ["Rate"] = true,
        ["Owed"] = true,
        ["LastPayment"] = true,
        ["Status"] = true,
    });

    protected override ColumnVisibilityDefaults ColumnVisibility => ColumnDefaults;

    [ObservableProperty]
    private bool _showIdColumn = ColumnDefaults.Load("Id");

    [ObservableProperty]
    private bool _showNameColumn = ColumnDefaults.Load("Name");

    [ObservableProperty]
    private bool _showLenderColumn = ColumnDefaults.Load("Lender");

    [ObservableProperty]
    private bool _showRateColumn = ColumnDefaults.Load("Rate");

    [ObservableProperty]
    private bool _showOwedColumn = ColumnDefaults.Load("Owed");

    [ObservableProperty]
    private bool _showLastPaymentColumn = ColumnDefaults.Load("LastPayment");

    [ObservableProperty]
    private bool _showStatusColumn = ColumnDefaults.Load("Status");

    #endregion

    [ObservableProperty]
    private string _owedText = string.Empty;

    [ObservableProperty]
    private string _paidThisYearText = string.Empty;

    [ObservableProperty]
    private string _interestThisYearText = string.Empty;

    [ObservableProperty]
    private bool _hasLoans;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterLoans();
        });

    private readonly List<LoanDisplayItem> _allLoans = [];

    /// <summary>Loans for display in the table.</summary>
    public BatchObservableCollection<LoanDisplayItem> Loans { get; } = [];

    protected override void OnSortOrPageChanged() => FilterLoans();

    public LoansPageViewModel(LoanModalsViewModel? modals = null)
    {
        _modals = modals;
        // The modals outlive this page, so filters applied before it was built still narrow the table and need their count shown.
        ActiveFilterCount = _modals?.ActiveFilterCount ?? 0;
        LoadLoans();

        EnableDeferredUndoRefresh(p => p == PageNames.Loans, LoadLoans);

        if (_modals != null)
        {
            _modals.LoansChanged += OnLoansChanged;
            _modals.FiltersApplied += OnFiltersApplied;
            _modals.FiltersCleared += OnFiltersCleared;
        }
    }

    /// <summary>Unsubscribes from the modals so this page stops reacting once another company is opened.</summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (_modals != null)
        {
            _modals.LoansChanged -= OnLoansChanged;
            _modals.FiltersApplied -= OnFiltersApplied;
            _modals.FiltersCleared -= OnFiltersCleared;
        }
    }

    private void OnLoansChanged(object? sender, EventArgs e) => LoadLoans();

    private void OnFiltersApplied(object? sender, EventArgs e)
    {
        ActiveFilterCount = _modals?.ActiveFilterCount ?? 0;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    private void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        SearchQuery = null;
        CurrentPage = 1;
        RefreshShowingLoading();
    }

    protected override void ClearTableFilters() => _modals?.ClearFiltersCommand.Execute(null);

    #region Data Loading

    private void LoadLoans()
    {
        _allLoans.Clear();

        var data = App.CompanyManager?.CompanyData;
        HasLoans = data?.Loans.Count > 0;
        if (data == null)
        {
            Loans.Clear();
            return;
        }

        _allLoans.AddRange(data.Loans.Select(l => new LoanDisplayItem(l, data)));
        UpdateStatistics(data);
        FilterLoans();
    }

    private void UpdateStatistics(CompanyData data)
    {
        var code = CurrencyService.CurrentCurrencyCode;
        var year = DateTime.Today.Year;
        var (owed, owedPending) = LoanBalances.OwedAt(data, DateTime.Today, code);
        var (paid, interest, paymentsPending) = LoanBalances.PaymentsBetween(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31), code);

        OwedText = owedPending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(owed, code);
        PaidThisYearText = paymentsPending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(paid, code);
        InterestThisYearText = paymentsPending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(interest, code);
    }

    internal void FilterLoans()
    {
        IEnumerable<LoanDisplayItem> filtered = _allLoans;

        if (_modals?.FilterStatus == "Owing")
            filtered = filtered.Where(l => !l.IsPaidOff);
        else if (_modals?.FilterStatus == "Paid off")
            filtered = filtered.Where(l => l.IsPaidOff);

        var list = filtered.OrderBy(l => l.IsPaidOff).ThenBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, l => [l.Id, l.Name, l.Lender, l.Loan.Notes]).ToList();

        var highlightId = HighlightTransactionId;
        NavigateToHighlightedItem(list, l => l.Id);
        foreach (var item in list)
            item.IsHighlighted = item.Id == highlightId;

        Loans.ReplaceAll(Paginate(list, "loan", "loans"));
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void NewLoan() => _modals?.OpenNewLoan();

    [RelayCommand]
    private void RecordPayment() => _modals?.OpenRecordPayment(null);

    [RelayCommand]
    private void RecordPaymentFor(LoanDisplayItem? item)
    {
        if (item != null) _modals?.OpenRecordPayment(item.Loan);
    }

    [RelayCommand]
    private void ShowHistory(LoanDisplayItem? item)
    {
        if (item != null) _modals?.OpenHistory(item.Loan);
    }

    [RelayCommand]
    private void EditLoan(LoanDisplayItem? item)
    {
        if (item != null) _modals?.OpenEditLoan(item.Loan);
    }

    [RelayCommand]
    private async Task DeleteLoan(LoanDisplayItem? item)
    {
        if (item != null && _modals != null)
            await _modals.DeleteLoan(item.Loan);
    }

    [RelayCommand]
    private void OpenFilter() => _modals?.OpenFilter();

    #endregion
}

/// <summary>
/// Display model for loans in the UI.
/// </summary>
public class LoanDisplayItem(Loan loan, CompanyData data)
{
    public Loan Loan { get; } = loan;

    public string Id => Loan.Id;

    public string Name => Loan.Name;

    public string Lender => Loan.Lender;

    public string RateText => Loan.AnnualRatePercent is { } rate ? $"{rate.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)}%" : string.Empty;

    public string OwedText { get; } = CurrencyInfo.FormatAmount(LoanBalances.OwedOn(data, loan.Id, DateTime.MaxValue), loan.Currency);

    public string LastPaymentText { get; } = data.LoanEntries
        .Where(e => e.LoanId == loan.Id && e.Kind == Core.Enums.LoanEntryKind.Payment)
        .Select(e => (DateTime?)e.Date)
        .Max() is { } last ? DateFormatService.Format(last) : string.Empty;

    public bool IsPaidOff { get; } = LoanBalances.IsPaidOff(data, loan);

    /// <summary>Why a filed return keeps the loan from being deleted, or null when none of its interest is in one.</summary>
    public string? LockedTooltip { get; } = FiledPeriodText.LoanTooltip(data, loan);

    public bool IsLocked => LockedTooltip != null;

    public string DeleteTip => LockedTooltip ?? "Delete".Translate();

    public string StatusText => IsPaidOff ? "Paid off".Translate() : "Owing".Translate();

    /// <summary>Set for the loan a Ctrl+K search result opened the page on.</summary>
    public bool IsHighlighted { get; set; }
}
