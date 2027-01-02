using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

public enum TransactionListState { List, FirstSync, NothingYet, Filtered, NoResults }

/// <summary>The Transactions tab: everything in the books plus what this phone added, searched and filtered on the phone.</summary>
public sealed partial class TransactionsViewModel : BooksViewModel
{
    internal const string StaleDismissedKey = SyncNotices.StaleDismissedKey;

    private readonly TransactionsHost _host;
    private readonly IClock? _clock;
    private IReadOnlyList<TransactionEntry> _entries = [];
    private RouteRequest? _applied;
    private bool _syncing;

    public TransactionsViewModel(IBooksHub? hub = null, TransactionsHost? host = null, IClock? clock = null) : base(hub)
    {
        _host = host ?? TransactionsHost.Default;
        _clock = clock;
        DisplaySettings.Current.Changed += OnDisplayChanged;
        RebuildEntries();
    }

    public IReadOnlyList<string> Segments { get; } = ["All".Translate(), "Money in".Translate(), "Money out".Translate()];

    [ObservableProperty]
    public partial TransactionFilter Filter { get; private set; } = TransactionFilter.Default;

    [ObservableProperty]
    public partial int SegmentIndex { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    /// <summary>The receipt chip: on for "Has receipt", and for "No receipt" when that was picked in the filters sheet.</summary>
    [ObservableProperty]
    public partial bool ReceiptChipChecked { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<TransactionDay> Days { get; private set; } = [];

    [ObservableProperty]
    public partial string? Summary { get; private set; }

    [ObservableProperty]
    public partial TransactionListState State { get; private set; }

    [ObservableProperty]
    public partial string EmptyTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? EmptyMessage { get; private set; }

    [ObservableProperty]
    public partial Geometry? EmptyIcon { get; private set; }

    /// <summary>The empty state's next step as a tonal button, such as "Add expense".</summary>
    [ObservableProperty]
    public partial string? EmptyActionText { get; private set; }

    /// <summary>The quieter way out of a filtered list, as a text button: "Clear filters" or "Clear search".</summary>
    [ObservableProperty]
    public partial string? ClearActionText { get; private set; }

    [ObservableProperty]
    public partial string PeriodText { get; private set; } = "All time".Translate();

    [ObservableProperty]
    public partial bool PeriodSet { get; private set; }

    [ObservableProperty]
    public partial string CategoryText { get; private set; } = "All categories".Translate();

    [ObservableProperty]
    public partial bool CategorySet { get; private set; }

    [ObservableProperty]
    public partial string MethodText { get; private set; } = "All payment methods".Translate();

    [ObservableProperty]
    public partial bool MethodSet { get; private set; }

    [ObservableProperty]
    public partial string ReceiptChipText { get; private set; } = "Has receipt".Translate();

    [ObservableProperty]
    public partial string? CounterpartyText { get; private set; }

    [ObservableProperty]
    public partial string FiltersText { get; private set; } = "Filters".Translate();

    [ObservableProperty]
    public partial bool FiltersSet { get; private set; }

    [ObservableProperty]
    public partial bool ShowClear { get; private set; }

    [ObservableProperty]
    public partial string FabText { get; private set; } = "Add".Translate();

    [ObservableProperty]
    public partial SyncNotice? Notice { get; private set; }

    /// <summary>A quiet line under the last day: how far back this phone keeps transactions.</summary>
    [ObservableProperty]
    public partial string? HistoryNote { get; private set; }

    public bool ShowList => State == TransactionListState.List;

    public bool ShowEmpty => State != TransactionListState.List;

    public DateOnly Today => DateOnly.FromDateTime((_clock ?? MobileApp.Clock).Now.LocalDateTime);

    public IReadOnlyList<TransactionEntry> Entries => _entries;

    public override void OnNavigatedTo(RouteRequest request)
    {
        // Going back to the list hands it the request it was opened with again; only a new request resets the filters.
        if (ReferenceEquals(request, _applied))
            return;
        _applied = request;
        Apply(request);
    }

    public override void OnClosed()
    {
        DisplaySettings.Current.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    /// <summary>Shows the list a route asks for, such as "transactions?segment=out&amp;period=this-month"; every filter it doesn't name is cleared.</summary>
    public void Apply(RouteRequest request)
    {
        var filter = TransactionFilter.Default with
        {
            Segment = request.Get("segment")?.Trim().ToLowerInvariant() switch
            {
                "in" or "revenue" => TransactionSegment.MoneyIn,
                "out" or "expenses" or "expense" => TransactionSegment.MoneyOut,
                _ => TransactionSegment.All
            },
            Period = Periods.FromKey(request.Get("period")) is { } period and not PeriodChoice.Custom ? period : PeriodChoice.AllTime,
            Category = Blank(request.Get("category")),
            PaymentMethod = Blank(request.Get("method")),
            Receipt = request.Get("receipt")?.ToLowerInvariant() switch
            {
                "with" or "yes" or "1" or "true" => ReceiptChoice.With,
                "without" or "no" or "0" or "false" => ReceiptChoice.Without,
                _ => ReceiptChoice.Any
            },
            CounterpartyId = Blank(request.Get("counterparty")),
            Search = request.Get("q") ?? string.Empty
        };
        if (Period(request) is { } custom)
            filter = filter with { Period = PeriodChoice.Custom, Custom = custom };
        if (filter.CounterpartyId is { } id)
            filter = filter with { CounterpartyName = Blank(request.Get("name")) ?? CounterpartyName(id) };
        SetFilter(filter);
    }

    /// <summary>Replaces the whole filter, keeping the segment control and search box in step.</summary>
    public void SetFilter(TransactionFilter filter)
    {
        _syncing = true;
        Filter = filter;
        SegmentIndex = (int)filter.Segment;
        SearchText = filter.Search;
        ReceiptChipChecked = filter.Receipt != ReceiptChoice.Any;
        _syncing = false;
        RebuildList();
    }

    protected override void OnBooksChanged() => RebuildEntries();

    protected override void OnCompanyChanged() => SetFilter(TransactionFilter.Default);

    partial void OnSegmentIndexChanged(int value)
    {
        if (_syncing)
            return;
        Filter = Filter with { Segment = (TransactionSegment)Math.Clamp(value, 0, 2) };
        RebuildList();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_syncing)
            return;
        Filter = Filter with { Search = value ?? string.Empty };
        RebuildList();
    }

    partial void OnReceiptChipCheckedChanged(bool value)
    {
        if (_syncing)
            return;
        Filter = Filter with { Receipt = value ? ReceiptChoice.With : ReceiptChoice.Any };
        RebuildList();
    }

    [RelayCommand]
    private void OpenRow(TransactionRow? row)
    {
        if (row is not null)
            _host.Open(row.Route);
    }

    [RelayCommand]
    private async Task ChoosePeriodAsync()
    {
        var today = Today;
        var without = Filter with { Period = PeriodChoice.AllTime, Custom = null };
        var options = Periods.Choices
            .Select(p => new ChoiceOption(Periods.Key(p), Periods.Label(p), Number(Count(without with { Period = p })), Filter.Period == p))
            .Append(new ChoiceOption(FiltersSheetModel.CustomKey, "Custom dates".Translate(),
                Filter is { Period: PeriodChoice.Custom, Custom: { } range } ? Periods.RangeText(range, today) : null,
                Filter.Period == PeriodChoice.Custom))
            .ToList();
        var picked = await _host.ChooseAsync(new ChoiceSheetModel("Period".Translate(), options));
        if (picked is null)
            return;
        if (picked.Key == FiltersSheetModel.CustomKey)
        {
            if (await PickRangeAsync(Filter.Custom) is { } custom)
                SetFilter(Filter with { Period = PeriodChoice.Custom, Custom = custom });
            return;
        }
        SetFilter(Filter with { Period = Periods.FromKey(picked.Key) ?? PeriodChoice.AllTime, Custom = null });
    }

    [RelayCommand]
    private async Task ChooseCategoryAsync()
    {
        var options = new List<ChoiceOption> { new(string.Empty, "All categories".Translate(), null, Filter.Category is null) };
        options.AddRange(Categories().Select(c => new ChoiceOption(c.Name, c.Name, Number(c.Count), c.Name.Equals(Filter.Category, StringComparison.OrdinalIgnoreCase))));
        var picked = await _host.ChooseAsync(new ChoiceSheetModel("Category".Translate(), options));
        if (picked is not null)
            SetFilter(Filter with { Category = Blank(picked.Key) });
    }

    [RelayCommand]
    private async Task ChooseMethodAsync()
    {
        var options = new List<ChoiceOption> { new(string.Empty, "All payment methods".Translate(), null, Filter.PaymentMethod is null) };
        options.AddRange(Methods().Select(m => new ChoiceOption(m.Value, m.Label, Number(m.Count), m.Value.Equals(Filter.PaymentMethod, StringComparison.OrdinalIgnoreCase))));
        var picked = await _host.ChooseAsync(new ChoiceSheetModel("Payment method".Translate(), options));
        if (picked is not null)
            SetFilter(Filter with { PaymentMethod = Blank(picked.Key) });
    }

    [RelayCommand]
    private async Task OpenFiltersAsync()
    {
        var model = new FiltersSheetModel(Filter, Today,
            Categories().Select(c => (c.Name, c.Name)).ToList(),
            Methods().Select(m => (m.Value, m.Label)).ToList(),
            Count, PickRangeAsync);
        if (await _host.EditFiltersAsync(model) is { } filter)
            SetFilter(filter with { Segment = Filter.Segment, Search = Filter.Search, CounterpartyId = Filter.CounterpartyId, CounterpartyName = Filter.CounterpartyName });
    }

    [RelayCommand]
    private void ClearFilters() => SetFilter(Filter.WithoutFilters());

    [RelayCommand]
    private void ClearSearch() => SetFilter(Filter with { Search = string.Empty });

    [RelayCommand]
    private void ClearCounterparty() => SetFilter(Filter with { CounterpartyId = null, CounterpartyName = null });

    /// <summary>The add button: an expense on Money out, revenue on Money in, and a choice of the two on All.</summary>
    [RelayCommand]
    private async Task AddAsync()
    {
        switch (Filter.Segment)
        {
            case TransactionSegment.MoneyOut:
                _host.Open(Routes.NewExpense);
                break;
            case TransactionSegment.MoneyIn:
                _host.Open(Routes.NewRevenue);
                break;
            default:
                if (await _host.ChooseAddAsync() is { } route)
                    _host.Open(route);
                break;
        }
    }

    [RelayCommand]
    private void ClearAction()
    {
        if (State == TransactionListState.NoResults)
            ClearSearch();
        else
            ClearFilters();
    }

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                _host.Open("settings/pair");
                break;
            case SyncNoticeKind.OlderCopy when Books is { } books:
                await books.AcceptOlderCopyAsync();
                break;
            case SyncNoticeKind.Problem:
                await RefreshCommand.ExecuteAsync(null);
                break;
        }
    }

    [RelayCommand]
    private async Task DismissNoticeAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.CopyReplaced when Books is { } books:
                await books.DismissNoticeAsync();
                break;
            case SyncNoticeKind.Stale:
                if (MobileApp.HasPlatform)
                    MobileApp.Preferences.SetString(StaleDismissedKey, Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                Notice = null;
                break;
        }
    }

    /// <summary>How many rows a filter shows now, for the sheets' "Show 38 transactions".</summary>
    public int Count(TransactionFilter filter) => TransactionList.Count(_entries, filter, Today);

    /// <summary>The categories of the rows the other filters leave, with how many rows each has, by name with Uncategorized last.</summary>
    public IReadOnlyList<(string Name, int Count)> Categories()
    {
        var without = Filter with { Category = null };
        return TransactionList.Filter(_entries, without, Today)
            .Where(e => e.Category is not null)
            .GroupBy(e => e.Category!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Name: g.First().Category!, Count: g.Count()))
            .OrderBy(c => TransactionRows.IsMeaningful(c.Name) ? 0 : 1)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The payment methods of the rows the other filters leave, in the computer's order.</summary>
    public IReadOnlyList<(string Value, string Label, int Count)> Methods()
    {
        var without = Filter with { PaymentMethod = null };
        var counts = TransactionList.Filter(_entries, without, Today)
            .Where(e => e.PaymentMethod is not null)
            .GroupBy(e => e.PaymentMethod!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => (Label: g.First().PaymentLabel ?? g.Key, Count: g.Count()), StringComparer.OrdinalIgnoreCase);
        var order = Snapshot?.Capabilities.PaymentMethods.Select(c => c.Value).ToList() ?? [];
        return counts
            .OrderBy(c => Position(order, c.Key))
            .ThenBy(c => c.Value.Label, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => (c.Key, c.Value.Label, c.Value.Count))
            .ToList();
    }

    private static int Position(List<string> order, string value)
    {
        var index = order.FindIndex(v => v.Equals(value, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    private Task<DayRange?> PickRangeAsync(DayRange? current)
    {
        var model = new RangeSheetModel(current, Today, range => Count(Filter with { Period = PeriodChoice.Custom, Custom = range }),
            weekStartsMonday: DisplaySettings.Current.DayFirst);
        return _host.ChooseRangeAsync(model);
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => RebuildList();

    private void RebuildEntries()
    {
        _entries = TransactionEntries.Build(Snapshot, Pending);
        RebuildList();
    }

    private void RebuildList()
    {
        var today = Today;
        var filter = Filter;
        var visible = TransactionList.Filter(_entries, filter, today);
        var days = TransactionList.Group(visible, filter.Segment, today);
        foreach (var day in days)
        {
            foreach (var row in day.Rows)
                row.Open = OpenRowCommand;
        }
        Days = days;
        Summary = visible.Count == 0 ? null : TransactionList.SummaryText(TransactionList.Totals(visible), filter.Segment);
        UpdateState(visible.Count, filter);
        UpdateChips(filter, today);
        UpdateNotice(visible.Count);
        HistoryNote = HistoryText(filter, today, visible.Count);
        FabText = filter.Segment switch
        {
            TransactionSegment.MoneyOut => "Add expense".Translate(),
            TransactionSegment.MoneyIn => "Add revenue".Translate(),
            _ => "Add".Translate()
        };
    }

    private void UpdateState(int visible, TransactionFilter filter)
    {
        ClearActionText = null;
        EmptyActionText = null;
        if (visible > 0)
        {
            State = TransactionListState.List;
        }
        else if (Snapshot is null)
        {
            State = TransactionListState.FirstSync;
            EmptyIcon = Icons.Sync;
            EmptyTitle = "Your books are on their way".Translate();
            EmptyMessage = "Keep Argo Books open on your computer for a moment.".Translate();
        }
        else if (filter.IsSearching)
        {
            State = TransactionListState.NoResults;
            EmptyIcon = Icons.Search;
            EmptyTitle = "No results for “{0}”".TranslateFormat(filter.Search.Trim());
            EmptyMessage = filter.HasFilters
                ? "Try another word, or search without the filters.".Translate()
                : "Try a name, an amount such as 84.20, or a reference.".Translate();
            ClearActionText = "Clear search".Translate();
        }
        else if (filter.HasFilters)
        {
            State = TransactionListState.Filtered;
            EmptyIcon = Icons.FilterList;
            EmptyTitle = "Nothing matches these filters".Translate();
            EmptyMessage = filter.Period == PeriodChoice.AllTime ? "Try another category or payment method.".Translate() : "Try a longer period, or another category.".Translate();
            ClearActionText = "Clear filters".Translate();
        }
        else
        {
            State = TransactionListState.NothingYet;
            (EmptyIcon, EmptyTitle, EmptyMessage, EmptyActionText) = filter.Segment switch
            {
                TransactionSegment.MoneyIn => (Icons.Payments, "No revenue yet".Translate(), "Revenue you add here or on your computer shows up here.".Translate(), "Add revenue".Translate()),
                TransactionSegment.MoneyOut => (Icons.ShoppingBag, "No expenses yet".Translate(), "Expenses you add here or on your computer show up here.".Translate(), "Add expense".Translate()),
                _ => ((Geometry)Icons.ReceiptLong, "No transactions yet".Translate(), "Expenses and revenue you add here or on your computer show up here.".Translate(), "Add expense".Translate())
            };
        }
        OnPropertyChanged(nameof(ShowList));
        OnPropertyChanged(nameof(ShowEmpty));
    }

    [RelayCommand]
    private void EmptyAction() => _host.Open(Filter.Segment == TransactionSegment.MoneyIn ? Routes.NewRevenue : Routes.NewExpense);

    private void UpdateChips(TransactionFilter filter, DateOnly today)
    {
        PeriodText = Periods.Label(filter.Period, filter.Custom, today);
        PeriodSet = filter.Period != PeriodChoice.AllTime;
        CategoryText = filter.Category ?? "All categories".Translate();
        CategorySet = filter.Category is not null;
        MethodText = filter.PaymentMethod is { } method
            ? TransactionEntries.LabelFor(TransactionEntries.PaymentLabels(Snapshot), method)
            : "All payment methods".Translate();
        MethodSet = filter.PaymentMethod is not null;
        ReceiptChipText = filter.Receipt == ReceiptChoice.Without ? "No receipt".Translate() : "Has receipt".Translate();
        CounterpartyText = filter.CounterpartyId is null ? null : filter.CounterpartyName ?? "One supplier or customer".Translate();
        FiltersSet = filter.HasFilters;
        FiltersText = filter.HasFilters ? "Filters · {0}".TranslateFormat(filter.Count) : "Filters".Translate();
        ShowClear = filter.HasFilters;
    }

    private void UpdateNotice(int visible)
    {
        var notice = SyncNotices.For(Status, (_clock ?? MobileApp.Clock).Now.UtcDateTime);
        if (notice?.Kind == SyncNoticeKind.FirstSync && Snapshot is null && visible == 0)
            notice = null;
        if (notice?.Kind == SyncNoticeKind.Stale && MobileApp.HasPlatform &&
            MobileApp.Preferences.GetString(StaleDismissedKey) == Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            notice = null;
        if (notice?.Kind == SyncNoticeKind.AppNeedsUpdate)
            notice = notice with { ActionText = null };
        Notice = notice;
    }

    private string? HistoryText(TransactionFilter filter, DateOnly today, int visible)
    {
        if (Snapshot is not { } books || visible == 0 || books.HistoryFrom == default)
            return null;
        if (filter.Range(today) is { } range && range.From >= books.HistoryFrom)
            return null;
        return "This phone keeps transactions from {0}. Older ones are on your computer.".TranslateFormat(DateText.Short(books.HistoryFrom, today));
    }

    private string? CounterpartyName(string id) =>
        Snapshot?.Lists.Suppliers.FirstOrDefault(s => s.Id == id)?.Name
        ?? Snapshot?.Lists.Customers.FirstOrDefault(c => c.Id == id)?.Name
        ?? Snapshot?.Lists.Transactions.FirstOrDefault(t => t.CounterpartyId == id)?.CounterpartyName;

    private static DayRange? Period(RouteRequest request) =>
        DateOnly.TryParse(request.Get("from"), CultureInfo.InvariantCulture, out var from) &&
        DateOnly.TryParse(request.Get("to"), CultureInfo.InvariantCulture, out var to)
            ? DayRange.Between(from, to)
            : null;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Number(int count) => count.ToString("N0", CultureInfo.CurrentCulture);
}
