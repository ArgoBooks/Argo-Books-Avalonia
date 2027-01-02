using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Contacts;

public enum ContactListState { Rows, Empty, Filtered, Waiting }

/// <summary>A filter chip in a list's chip row; chips in the same group widen the list, chips in different groups narrow it.</summary>
public sealed partial class ListChip : ObservableObject
{
    private readonly Action _changed;

    public ListChip(string key, string text, string group, Action changed)
    {
        Key = key;
        Text = text;
        Group = group;
        _changed = changed;
    }

    public string Key { get; }

    public string Text { get; }

    public string Group { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => _changed();
}

/// <summary>What a list builds for the current search, chips and sort: the rows shown, how many there are in all, and the summary line.</summary>
public sealed record ContactListResult(IReadOnlyList<ContactRow> Rows, int TotalCount, string Summary);

/// <summary>The customers, suppliers, products and quotes lists: search, chips, an optional sort, a summary line and the empty states.</summary>
public abstract partial class ContactListViewModel : ContactsViewModel
{
    private bool _quiet = true;
    private bool _argumentsApplied;

    protected ContactListViewModel(IBooksHub? hub, IExternalLauncher? launcher) : base(hub, launcher)
    {
    }

    public abstract string Title { get; }

    public abstract string SearchHint { get; }

    public IReadOnlyList<ListChip> Chips { get; private set; } = [];

    public IReadOnlyList<string> SortOptions { get; private set; } = [];

    public bool HasSort => SortOptions.Count > 0;

    public string SortText => HasSort ? SortOptions[Math.Clamp(SortIndex, 0, SortOptions.Count - 1)] : string.Empty;

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int SortIndex { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ContactRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial ContactListState State { get; private set; } = ContactListState.Waiting;

    /// <summary>True when any chip is on, which shows the Clear button at the end of the chip row.</summary>
    [ObservableProperty]
    public partial bool HasCheckedChips { get; private set; }

    public bool ShowRows => State == ContactListState.Rows;

    public bool ShowEmpty => State == ContactListState.Empty;

    public bool ShowFiltered => State == ContactListState.Filtered;

    public bool ShowWaiting => State == ContactListState.Waiting;

    public bool ShowControls => State != ContactListState.Waiting && State != ContactListState.Empty;

    public abstract Geometry EmptyIcon { get; }

    public abstract string EmptyTitle { get; }

    public abstract string EmptyMessage { get; }

    public virtual string? EmptyActionText => null;

    /// <summary>The button that adds to the list, or null for a list the phone can't add to.</summary>
    public virtual string? AddText => null;

    protected virtual bool CanAdd => false;

    public bool ShowAdd => AddText is not null && CanAdd && State != ContactListState.Waiting;

    /// <summary>"Clear search" when only the search narrows the list, "Clear filters" when chips do.</summary>
    public string ClearText => HasCheckedChips ? ContactsText.ClearFilters : ContactsText.ClearSearch;

    /// <summary>"Nothing matches these filters", or "Nothing matches “zebra”" when only the search narrows the list.</summary>
    public string FilteredText => HasCheckedChips || string.IsNullOrWhiteSpace(Search) ? ContactsText.FilteredTitle : "Nothing matches \u201C{0}\u201D".TranslateFormat(Search.Trim());

    /// <summary>Sets the chips and sort choices, then builds the first rows; derived constructors call it last.</summary>
    protected void Start(IEnumerable<(string Key, string Text, string Group)> chips, IReadOnlyList<string>? sortOptions = null)
    {
        Chips = chips.Select(c => new ListChip(c.Key, c.Text, c.Group, Rebuild)).ToList();
        SortOptions = sortOptions ?? [];
        _quiet = false;
        RefreshNotice();
        Rebuild();
    }

    /// <summary>The rows for the current search, chips and sort, read from the books and the phone's own items.</summary>
    protected abstract ContactListResult Build(PhoneSnapshot books, IReadOnlyList<PendingItem> pending, string search);

    protected bool IsOn(string key) => Chips.Any(c => c.IsChecked && c.Key == key);

    /// <summary>Whether anything in a chip group is on; an empty group lets everything through.</summary>
    protected bool AnyOn(string group) => Chips.Any(c => c.IsChecked && c.Group == group);

    /// <summary>True when every word of the search appears in one of the fields.</summary>
    protected static bool Matches(string search, params string?[] fields)
    {
        if (string.IsNullOrWhiteSpace(search))
            return true;
        foreach (var word in search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!fields.Any(f => f is not null && f.Contains(word, StringComparison.CurrentCultureIgnoreCase)))
                return false;
        }
        return true;
    }

    protected virtual void RunEmptyActionCore()
    {
    }

    protected virtual void RunAddCore()
    {
    }

    /// <summary>Reads route arguments such as ?q=, ?filter= and ?sort= the first time the list opens.</summary>
    protected virtual void ApplyArguments(RouteRequest request)
    {
    }

    protected void CheckChip(string key)
    {
        foreach (var chip in Chips.Where(c => c.Key == key))
            chip.IsChecked = true;
    }

    public override void OnNavigatedTo(RouteRequest request)
    {
        if (_argumentsApplied)
            return;
        _argumentsApplied = true;
        _quiet = true;
        if (request.Get("q") is { Length: > 0 } query)
            Search = query;
        ApplyArguments(request);
        _quiet = false;
        Rebuild();
    }

    protected override void OnCompanyChanged()
    {
        _quiet = true;
        Search = string.Empty;
        SortIndex = 0;
        foreach (var chip in Chips)
            chip.IsChecked = false;
        _quiet = false;
    }

    protected sealed override void Rebuild()
    {
        if (_quiet)
            return;
        HasCheckedChips = Chips.Any(c => c.IsChecked);
        OnPropertyChanged(nameof(ClearText));
        OnPropertyChanged(nameof(FilteredText));
        if (Snapshot is not { } books)
        {
            Rows = [];
            Summary = string.Empty;
            SetState(ContactListState.Waiting);
            return;
        }

        var result = Build(books, Pending, Search.Trim());
        for (var i = 0; i < result.Rows.Count; i++)
        {
            var row = result.Rows[i];
            row.ShowDivider = i > 0;
            if (row.Route is { } route)
                row.Open = new RelayCommand(() => Navigate(route));
        }
        Rows = result.Rows;
        Summary = result.Rows.Count > 0 ? result.Summary : string.Empty;
        SetState(result.Rows.Count > 0 ? ContactListState.Rows
            : result.TotalCount == 0 && !HasCheckedChips && string.IsNullOrWhiteSpace(Search) ? ContactListState.Empty
            : ContactListState.Filtered);
    }

    partial void OnSearchChanged(string value) => Rebuild();

    partial void OnSortIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SortText));
        Rebuild();
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _quiet = true;
        Search = string.Empty;
        foreach (var chip in Chips)
            chip.IsChecked = false;
        _quiet = false;
        Rebuild();
    }

    [RelayCommand]
    private void ClearChips()
    {
        _quiet = true;
        foreach (var chip in Chips)
            chip.IsChecked = false;
        _quiet = false;
        Rebuild();
    }

    [RelayCommand]
    private async Task ChooseSortAsync()
    {
        if (!HasSort || !MobileApp.HasRoot)
            return;
        var picked = await MobileApp.Sheets.ShowAsync(new SortSheet(SortOptions, SortIndex), new SheetOptions { Title = ContactsText.SortTitle });
        if (picked is int index)
            SortIndex = index;
    }

    [RelayCommand]
    private void RunEmptyAction() => RunEmptyActionCore();

    [RelayCommand]
    private void Add() => RunAddCore();

    private void SetState(ContactListState state)
    {
        State = state;
        OnPropertyChanged(nameof(ShowRows));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowFiltered));
        OnPropertyChanged(nameof(ShowWaiting));
        OnPropertyChanged(nameof(ShowControls));
        OnPropertyChanged(nameof(ShowAdd));
    }
}
