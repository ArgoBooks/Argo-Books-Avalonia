using ArgoBooks.Mobile.UI.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>A radio row: the value it stands for, its words, an optional count on the right, and whether it is the current one.</summary>
public sealed record ChoiceOption(string Key, string Label, string? Detail = null, bool IsSelected = false);

public sealed record ChoiceSheetModel(string Title, IReadOnlyList<ChoiceOption> Options);


/// <summary>A chip in the filters sheet; checking it picks it within its group.</summary>
public sealed partial class FilterChipOption : ObservableObject
{
    private readonly FilterChipGroup _group;

    public FilterChipOption(string key, string label, FilterChipGroup group)
    {
        Key = key;
        Label = label;
        _group = group;
    }

    public string Key { get; }

    [ObservableProperty]
    public partial string Label { get; set; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => _group.Toggled(this, value);
}

/// <summary>One section of the filters sheet: one choice at most, or its default when none.</summary>
public sealed class FilterChipGroup
{
    private readonly string _defaultKey;
    private bool _updating;

    public FilterChipGroup(string title, string defaultKey)
    {
        Title = title;
        _defaultKey = defaultKey;
    }

    public string Title { get; }

    public List<FilterChipOption> Options { get; } = [];

    public string SelectedKey { get; private set; } = string.Empty;

    public event Action? Changed;

    public FilterChipOption Add(string key, string label)
    {
        var option = new FilterChipOption(key, label, this);
        Options.Add(option);
        return option;
    }

    public void Select(string? key)
    {
        _updating = true;
        SelectedKey = key ?? _defaultKey;
        foreach (var option in Options)
            option.IsChecked = option.Key == SelectedKey;
        _updating = false;
    }

    internal void Toggled(FilterChipOption option, bool isChecked)
    {
        if (_updating)
            return;
        if (isChecked)
            Select(option.Key);
        else if (option.Key == SelectedKey)
            Select(_defaultKey);
        Changed?.Invoke();
    }
}

/// <summary>Every filter in one sheet; changes wait until "Show 38 transactions" and the count follows each tap.</summary>
public sealed partial class FiltersSheetModel : ObservableObject
{
    public const string CustomKey = "custom";
    public const string AnyKey = "";

    private readonly Func<TransactionFilter, int> _count;
    private readonly Func<DayRange?, Task<DayRange?>> _pickRange;
    private readonly DateOnly _today;

    public FiltersSheetModel(TransactionFilter current, DateOnly today, IReadOnlyList<(string Key, string Label)> categories,
        IReadOnlyList<(string Key, string Label)> methods, Func<TransactionFilter, int> count, Func<DayRange?, Task<DayRange?>> pickRange)
    {
        _count = count;
        _pickRange = pickRange;
        _today = today;
        Staged = current;

        Period = new FilterChipGroup("Period".Translate(), Periods.Key(PeriodChoice.AllTime));
        foreach (var choice in Periods.Choices)
            Period.Add(Periods.Key(choice), Periods.Label(choice));
        CustomOption = Period.Add(CustomKey, CustomLabel(current));
        Period.Select(Periods.Key(current.Period));

        Category = new FilterChipGroup("Category".Translate(), AnyKey);
        Category.Add(AnyKey, "All categories".Translate());
        foreach (var (key, label) in categories)
            Category.Add(key, label);
        Category.Select(current.Category ?? AnyKey);

        Method = new FilterChipGroup("Payment method".Translate(), AnyKey);
        Method.Add(AnyKey, "All payment methods".Translate());
        foreach (var (key, label) in methods)
            Method.Add(key, label);
        Method.Select(current.PaymentMethod ?? AnyKey);

        Receipt = new FilterChipGroup("Receipt".Translate(), nameof(ReceiptChoice.Any));
        Receipt.Add(nameof(ReceiptChoice.Any), "Any".Translate());
        Receipt.Add(nameof(ReceiptChoice.With), "With a receipt".Translate());
        Receipt.Add(nameof(ReceiptChoice.Without), "Without a receipt".Translate());
        Receipt.Select(current.Receipt.ToString());

        Period.Changed += OnPeriodChanged;
        Category.Changed += Restage;
        Method.Changed += Restage;
        Receipt.Changed += Restage;
        Recount();
    }

    public FilterChipGroup Period { get; }

    public FilterChipGroup Category { get; }

    public FilterChipGroup Method { get; }

    public FilterChipGroup Receipt { get; }

    public FilterChipOption CustomOption { get; }

    public IReadOnlyList<FilterChipGroup> Groups => [Period, Category, Method, Receipt];

    /// <summary>The filter the sheet would apply now.</summary>
    [ObservableProperty]
    public partial TransactionFilter Staged { get; private set; }

    [ObservableProperty]
    public partial int Matches { get; private set; }

    [ObservableProperty]
    public partial string ShowText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanShow { get; private set; }

    [ObservableProperty]
    public partial bool CanClear { get; private set; }

    [RelayCommand]
    private void ClearAll()
    {
        Staged = Staged.WithoutFilters();
        Period.Select(null);
        Category.Select(null);
        Method.Select(null);
        Receipt.Select(null);
        CustomOption.Label = CustomLabel(Staged);
        Recount();
    }

    private async void OnPeriodChanged()
    {
        if (Period.SelectedKey != CustomKey)
        {
            Restage();
            return;
        }
        var picked = await _pickRange(Staged.Custom);
        if (picked is { } range)
        {
            Staged = Staged with { Period = PeriodChoice.Custom, Custom = range };
            CustomOption.Label = CustomLabel(Staged);
        }
        Period.Select(Periods.Key(Staged.Period));
        Restage();
    }

    private string CustomLabel(TransactionFilter filter) =>
        filter.Period == PeriodChoice.Custom && filter.Custom is { } range ? Periods.RangeText(range, _today) : "Custom dates".Translate();

    private void Restage()
    {
        var period = Periods.FromKey(Period.SelectedKey) ?? PeriodChoice.AllTime;
        Staged = Staged with
        {
            Period = period == PeriodChoice.Custom && Staged.Custom is null ? PeriodChoice.AllTime : period,
            Category = string.IsNullOrEmpty(Category.SelectedKey) ? null : Category.SelectedKey,
            PaymentMethod = string.IsNullOrEmpty(Method.SelectedKey) ? null : Method.SelectedKey,
            Receipt = Enum.TryParse<ReceiptChoice>(Receipt.SelectedKey, out var receipt) ? receipt : ReceiptChoice.Any
        };
        Recount();
    }

    private void Recount()
    {
        Matches = _count(Staged);
        ShowText = Matches == 0 ? "Nothing to show".Translate() : (Matches == 1 ? "Show 1 transaction".Translate() : "Show {0} transactions".TranslateFormat(Matches.ToString("N0", PhoneLanguage.Culture)));
        CanShow = Matches > 0;
        CanClear = Staged.HasFilters;
    }
}

/// <summary>A day in the calendar grid.</summary>
public sealed class CalendarDay
{
    public required DateOnly Date { get; init; }

    public required bool IsInMonth { get; init; }

    public bool IsToday { get; init; }

    public bool IsStart { get; init; }

    public bool IsEnd { get; init; }

    /// <summary>Between the two ends, not counting them.</summary>
    public bool IsBetween { get; init; }

    /// <summary>The range band continues to the left or right of this cell.</summary>
    public bool BandLeft { get; init; }

    public bool BandRight { get; init; }

    public string Text => Date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public bool IsEndpoint => IsStart || IsEnd;
}

/// <summary>The custom dates sheet: a month grid where the first tap sets the start and the second the end.</summary>
public sealed partial class RangeSheetModel : ObservableObject
{
    private readonly Func<DayRange, int> _count;

    public RangeSheetModel(DayRange? current, DateOnly today, Func<DayRange, int> count, bool weekStartsMonday)
    {
        _count = count;
        Today = today;
        WeekStartsMonday = weekStartsMonday;
        From = current?.From;
        To = current?.To;
        var shown = current?.To ?? today;
        Month = new DateOnly(shown.Year, shown.Month, 1);
        Refresh();
    }

    public DateOnly Today { get; }

    public bool WeekStartsMonday { get; }

    public IReadOnlyList<string> WeekdayNames => WeekStartsMonday
        ? ["M", "T", "W", "T", "F", "S", "S"]
        : ["S", "M", "T", "W", "T", "F", "S"];

    [ObservableProperty]
    public partial DateOnly Month { get; private set; }

    [ObservableProperty]
    public partial DateOnly? From { get; private set; }

    [ObservableProperty]
    public partial DateOnly? To { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<CalendarDay> Days { get; private set; } = [];

    [ObservableProperty]
    public partial string MonthTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FromText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool PickingEnd { get; private set; }

    [ObservableProperty]
    public partial string ShowText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanShow { get; private set; }

    /// <summary>The days picked so far; one tap picks a single day.</summary>
    public DayRange? Range => From is { } from ? DayRange.Between(from, To ?? from) : null;

    [RelayCommand]
    private void PreviousMonth()
    {
        Month = Month.AddMonths(-1);
        Refresh();
    }

    [RelayCommand]
    private void NextMonth()
    {
        Month = Month.AddMonths(1);
        Refresh();
    }

    [RelayCommand]
    public void Pick(CalendarDay? day)
    {
        if (day is null)
            return;
        if (From is null || To is not null)
        {
            From = day.Date;
            To = null;
        }
        else
        {
            var range = DayRange.Between(From.Value, day.Date);
            From = range.From;
            To = range.To;
        }
        if (!day.IsInMonth)
            Month = new DateOnly(day.Date.Year, day.Date.Month, 1);
        Refresh();
    }

    private void Refresh()
    {
        MonthTitle = DateText.Month(Month);
        var range = Range;
        FromText = From is { } from ? DateText.Short(from, Today) : "Pick a day".Translate();
        ToText = To is { } to ? DateText.Short(to, Today) : From is null ? "Pick a day".Translate() : "Pick the last day".Translate();
        PickingEnd = From is not null && To is null;
        var count = range is { } r ? _count(r) : 0;
        CanShow = range is not null && count > 0;
        ShowText = range is null ? "Pick the first day".Translate()
            : count == 0 ? "Nothing on these days".Translate()
            : count == 1 ? "Show 1 transaction".Translate() : "Show {0} transactions".TranslateFormat(count.ToString("N0", PhoneLanguage.Culture));

        var offset = WeekStartsMonday ? ((int)Month.DayOfWeek + 6) % 7 : (int)Month.DayOfWeek;
        var first = Month.AddDays(-offset);
        var weeks = (offset + DateTime.DaysInMonth(Month.Year, Month.Month) + 6) / 7;
        var days = new List<CalendarDay>(weeks * 7);
        for (var i = 0; i < weeks * 7; i++)
        {
            var date = first.AddDays(i);
            var inMonth = date.Month == Month.Month && date.Year == Month.Year;
            var inRange = range is { } band && band.From != band.To && band.Contains(date);
            days.Add(new CalendarDay
            {
                Date = date,
                IsInMonth = inMonth,
                IsToday = date == Today,
                IsStart = range is { } s && date == s.From,
                IsEnd = range is { } e && date == e.To,
                IsBetween = inRange && range is { } b && date != b.From && date != b.To,
                BandLeft = inMonth && inRange && range is { } l && date != l.From,
                BandRight = inMonth && inRange && range is { } rr && date != rr.To
            });
        }
        Days = days;
    }
}
