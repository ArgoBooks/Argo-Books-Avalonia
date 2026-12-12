using ArgoBooks.Helpers;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Globalization;

namespace ArgoBooks.ViewModels;

/// <summary>
/// ViewModel for the Owner Money page, which lists what the owner put into the business and took out of it.
/// </summary>
public partial class OwnerMoneyPageViewModel : SortablePageViewModelBase
{
    private readonly OwnerMoneyModalsViewModel? _modals;

    [ObservableProperty]
    private string _moneyInThisYear = string.Empty;

    [ObservableProperty]
    private string _moneyOutThisYear = string.Empty;

    [ObservableProperty]
    private string _netThisYear = string.Empty;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value)
        => DebounceSearch(() =>
        {
            CurrentPage = 1;
            FilterEntries();
        });

    [ObservableProperty]
    private int _activeFilterCount;

    private readonly List<OwnerMoneyDisplayItem> _allEntries = [];

    /// <summary>Entries for display in the table.</summary>
    public BatchObservableCollection<OwnerMoneyDisplayItem> Entries { get; } = [];

    protected override void OnSortOrPageChanged() => FilterEntries();

    public OwnerMoneyPageViewModel(OwnerMoneyModalsViewModel? modals = null)
    {
        _modals = modals;
        LoadEntries();

        EnableDeferredUndoRefresh(p => p == PageNames.OwnerMoney, LoadEntries);

        if (_modals != null)
            _modals.EntriesChanged += OnEntriesChanged;
    }

    /// <summary>Unsubscribes from the modals so this page stops reacting once another company is opened.</summary>
    public override void Cleanup()
    {
        base.Cleanup();
        if (_modals != null)
            _modals.EntriesChanged -= OnEntriesChanged;
    }

    private void OnEntriesChanged(object? sender, EventArgs e) => LoadEntries();

    public void OnFiltersApplied(object? sender, EventArgs e)
    {
        ActiveFilterCount = _modals?.ActiveFilterCount ?? 0;
        CurrentPage = 1;
        FilterEntries();
    }

    public void OnFiltersCleared(object? sender, EventArgs e)
    {
        ActiveFilterCount = 0;
        SearchQuery = null;
        CurrentPage = 1;
        FilterEntries();
    }

    protected override void ClearTableFilters() => _modals?.ClearFiltersCommand.Execute(null);

    #region Data Loading

    private void LoadEntries()
    {
        _allEntries.Clear();

        var data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            Entries.Clear();
            return;
        }

        _allEntries.AddRange(data.OwnerMoney.Select(e => new OwnerMoneyDisplayItem(e)));
        UpdateStatistics(data);
        FilterEntries();
    }

    private void UpdateStatistics(Core.Data.CompanyData data)
    {
        var code = CurrencyService.CurrentCurrencyCode;
        var year = DateTime.Today.Year;
        var (moneyIn, moneyOut, pending) = OwnerMoneyTotals.Between(data, new DateTime(year, 1, 1), new DateTime(year, 12, 31), code);

        MoneyInThisYear = pending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(moneyIn, code);
        MoneyOutThisYear = pending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(moneyOut, code);
        NetThisYear = pending ? CurrencyService.PendingMarker : CurrencyInfo.FormatAmount(moneyIn - moneyOut, code);
    }

    private static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        return !string.IsNullOrWhiteSpace(text)
            && (decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out amount)
                || decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out amount));
    }

    internal void FilterEntries()
    {
        IEnumerable<OwnerMoneyDisplayItem> filtered = _allEntries;

        if (_modals != null)
        {
            if (_modals.FilterType == "Money In")
                filtered = filtered.Where(e => e.IsIn);
            else if (_modals.FilterType == "Money Out")
                filtered = filtered.Where(e => !e.IsIn);

            if (_modals.FilterDateFrom is { } from)
                filtered = filtered.Where(e => e.Entry.Date.Date >= from.Date);
            if (_modals.FilterDateTo is { } to)
                filtered = filtered.Where(e => e.Entry.Date.Date <= to.Date);
            if (TryAmount(_modals.FilterAmountMin, out var min))
                filtered = filtered.Where(e => e.Entry.Amount >= min);
            if (TryAmount(_modals.FilterAmountMax, out var max))
                filtered = filtered.Where(e => e.Entry.Amount <= max);
        }

        var list = filtered.OrderByDescending(e => e.Entry.Date).ThenByDescending(e => e.Id, StringComparer.Ordinal).ToList();

        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, e => [e.Id, e.Entry.Description, e.Entry.Notes]).ToList();

        Entries.ReplaceAll(Paginate(list, "entry", "entries"));
    }

    #endregion

    #region Commands

    [RelayCommand]
    private void AddMoneyIn() => _modals?.OpenAddModal(OwnerMoneyDirection.In);

    [RelayCommand]
    private void AddMoneyOut() => _modals?.OpenAddModal(OwnerMoneyDirection.Out);

    [RelayCommand]
    private void EditEntry(OwnerMoneyDisplayItem? item)
    {
        if (item != null) _modals?.OpenEditModal(item.Entry);
    }

    [RelayCommand]
    private async Task DeleteEntry(OwnerMoneyDisplayItem? item)
    {
        if (item != null && _modals != null)
            await _modals.DeleteEntry(item.Entry);
    }

    [RelayCommand]
    private void OpenFilter() => _modals?.OpenFilter();

    #endregion
}

/// <summary>
/// Display model for owner money entries in the UI.
/// </summary>
public class OwnerMoneyDisplayItem(OwnerMoneyEntry entry)
{
    public OwnerMoneyEntry Entry { get; } = entry;

    public string Id => Entry.Id;

    public string DateText => DateFormatService.Format(Entry.Date);

    public bool IsIn => Entry.Direction == OwnerMoneyDirection.In;

    public string TypeText => IsIn ? "In".Translate() : "Out".Translate();

    public string Description => !string.IsNullOrWhiteSpace(Entry.Description)
        ? Entry.Description
        : IsIn ? "Money in".Translate() : "Money out".Translate();

    public string AmountText => (IsIn ? "+" : "−") + CurrencyInfo.FormatAmount(Entry.Amount, Entry.Currency);

    public bool IsBankMatched => Entry.BankMatched;
}
