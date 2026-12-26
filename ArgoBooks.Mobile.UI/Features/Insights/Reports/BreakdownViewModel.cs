using ArgoBooks.Mobile.UI.Controls;
using System.Globalization;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

public enum BreakdownKind { Spending, Sales }

/// <summary>One line of a meter list: a category or customer, its amount, its bar against the largest and its share of the whole.</summary>
public sealed record MeterItem(string Label, decimal Amount, double Fraction, string ShareText, string? Route = null)
{
    public bool CanOpen => Route is not null;
}

/// <summary>One customer's sales in a period.</summary>
public sealed record CustomerSales(string? CustomerId, string Name, decimal Amount);

/// <summary>Sales in a period by customer, largest first, with the rows still waiting for an exchange rate left out and counted.</summary>
public sealed record SalesBreakdown(IReadOnlyList<CustomerSales> Customers, decimal Total, int PendingCount)
{
    public int Count => Customers.Count;
}

/// <summary>Spending by category or sales by customer for a period: a meter list of the largest five and the rest, with the whole list a tap away.</summary>
public sealed partial class BreakdownViewModel : InsightsViewModel
{
    private const int TopCount = 5;
    private const int MostShown = 30;
    private string _period;

    public BreakdownViewModel(BreakdownKind kind, string? period = null, IBooksHub? hub = null) : base(hub)
    {
        Kind = kind;
        _period = period ?? PeriodMemory.Load();
        Title = kind == BreakdownKind.Spending ? "Spending by category".Translate() : "Sales by customer".Translate();
        Rebuild();
    }

    public BreakdownKind Kind { get; }

    public string Title { get; }

    public string ListTitle => Kind == BreakdownKind.Spending ? "By category".Translate() : "By customer".Translate();

    [ObservableProperty]
    public partial string Period { get; private set; } = SnapPeriodKeys.ThisYear;

    [ObservableProperty]
    public partial string PeriodText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RangeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string HeroLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial decimal? HeroAmount { get; private set; }

    [ObservableProperty]
    public partial string? HeroCaption { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<MeterItem> Items { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasItems { get; private set; }

    [ObservableProperty]
    public partial bool ShowAll { get; private set; }

    /// <summary>"Show all 10" while folded, "Show the top five" when open, or null when there is nothing more.</summary>
    [ObservableProperty]
    public partial string? ShowAllText { get; private set; }

    [ObservableProperty]
    public partial string? Note { get; private set; }

    [ObservableProperty]
    public partial bool HasPeriods { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial string EmptyTitle { get; private set; } = string.Empty;

    public string EmptyMessage => Kind == BreakdownKind.Spending
        ? "Expenses you add here or on your computer show up here.".Translate()
        : "Sales you record here or on your computer show up here.".Translate();

    public string EmptyAction => Kind == BreakdownKind.Spending ? "Add expense".Translate() : "Add revenue".Translate();

    public Avalonia.Media.Geometry EmptyIcon => Kind == BreakdownKind.Spending ? Icons.ShoppingBag : Icons.Payments;

    protected override void OnBooksChanged() => Rebuild();

    public override void OnNavigatedTo(RouteRequest request)
    {
        if (request.Get("period") is { Length: > 0 } period && period != _period)
        {
            _period = period;
            Rebuild();
        }
    }

    /// <summary>The periods the books have figures for, in the usual order.</summary>
    public IReadOnlyList<string> Periods =>
        Snapshot is not { } books ? []
            : Kind == BreakdownKind.Spending
                ? SnapPeriodKeys.All.Where(k => books.Figures.TopExpenseCategories.Any(c => c.PeriodKey == k)).ToList()
                : SnapPeriodKeys.All.Where(k => books.Figures.Periods.Any(p => p.Key == k)).ToList();

    public void ShowPeriod(string period)
    {
        _period = period;
        PeriodMemory.Save(period);
        Rebuild();
    }

    [RelayCommand]
    private void ToggleShowAll()
    {
        ShowAll = !ShowAll;
        Rebuild();
    }

    [RelayCommand]
    private void OpenItem(MeterItem? item)
    {
        if (item?.Route is { } route)
            Open(route);
    }

    [RelayCommand]
    private void Add() => Open(Kind == BreakdownKind.Spending ? Routes.NewExpense : Routes.NewRevenue);

    [RelayCommand]
    private async Task PickPeriodAsync()
    {
        if (Snapshot is not { } books)
            return;
        var choices = Periods.Select(k =>
        {
            var period = books.Figures.Periods.FirstOrDefault(p => p.Key == k);
            return new Choice(k, InsightsFormat.PeriodName(k, period?.Label), period is null ? null : InsightsFormat.Range(period.From, period.To));
        }).ToList();
        if (await ChoiceSheet.PickAsync("Period".Translate(), choices, Period) is { } picked && picked != Period)
            ShowPeriod(picked);
    }

    /// <summary>Adds up the revenue rows in a period by customer; rows still waiting for an exchange rate are in another currency, so they are counted apart.</summary>
    public static SalesBreakdown SalesByCustomer(PhoneSnapshot books, SnapPeriod period)
    {
        var inPeriod = books.Lists.Transactions
            .Where(t => t.Kind == SnapTransactionKind.Revenue && t.Date >= period.From && t.Date <= period.To)
            .ToList();
        var customers = inPeriod
            .Where(t => !t.Pending)
            .GroupBy(t => string.IsNullOrEmpty(t.CounterpartyId) ? "name:" + (t.CounterpartyName ?? string.Empty) : t.CounterpartyId!)
            .Select(g => new CustomerSales(
                g.First().CounterpartyId is { Length: > 0 } id ? id : null,
                g.Select(t => t.CounterpartyName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? "No customer".Translate(),
                g.Sum(t => t.Total)))
            .Where(c => c.Amount != 0)
            .OrderByDescending(c => c.Amount)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new SalesBreakdown(customers, customers.Sum(c => c.Amount), inPeriod.Count(t => t.Pending));
    }

    /// <summary>The meter rows: the largest five then the rest as one line, or every line when showAll is set.</summary>
    public static IReadOnlyList<MeterItem> Meters(IReadOnlyList<(string Label, decimal Amount, string? Route)> parts, decimal total, bool showAll, string restLabel, string ofWhat)
    {
        var shown = parts.Take(showAll ? MostShown : TopCount).ToList();
        var rest = total - shown.Sum(p => p.Amount);
        var lines = shown.Select(p => (p.Label, p.Amount, p.Route)).ToList();
        if (rest > 0.005m)
            lines.Add((restLabel, rest, null));
        var largest = lines.Count == 0 ? 0 : lines.Max(l => l.Amount);
        return lines.Select(l => new MeterItem(
            l.Label,
            l.Amount,
            largest <= 0 ? 0 : (double)(l.Amount / largest),
            Share(l.Amount, total, ofWhat),
            l.Route)).ToList();
    }

    /// <summary>The expenses behind one spending row: that category in the same period.</summary>
    public static string CategoryRoute(string category, string period) =>
        $"{Routes.Transactions}?segment=out&category={Uri.EscapeDataString(category)}&period={Uri.EscapeDataString(period)}";

    private static string Share(decimal amount, decimal total, string ofWhat)
    {
        if (total <= 0)
            return string.Empty;
        var percent = amount / total * 100;
        var whole = Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        if (ofWhat == "spending")
            return percent < 0.5m ? "Under 1% of spending".Translate() : "{0}% of spending".TranslateFormat(whole);
        return percent < 0.5m ? "Under 1% of sales".Translate() : "{0}% of sales".TranslateFormat(whole);
    }

    private void Rebuild()
    {
        UpdateNotice();
        var books = Snapshot;
        var periods = Periods;
        HasPeriods = periods.Count > 0;
        var key = periods.Contains(_period) ? _period : periods.Contains(SnapPeriodKeys.ThisYear) ? SnapPeriodKeys.ThisYear : periods.FirstOrDefault() ?? _period;
        Period = key;
        var period = books?.Figures.Periods.FirstOrDefault(p => p.Key == key);
        PeriodText = InsightsFormat.PeriodName(key, period?.Label);
        RangeText = period is null ? string.Empty : InsightsFormat.Range(period.From, period.To);
        var phrase = InsightsFormat.PeriodPhrase(key, period?.Label);

        if (books is null || !HasPeriods)
        {
            Items = [];
            HasItems = false;
            ShowEmpty = books is not null;
            EmptyTitle = Kind == BreakdownKind.Spending ? "No spending yet".Translate() : "No sales yet".Translate();
            HeroAmount = null;
            ShowAllText = null;
            Note = null;
            return;
        }

        IReadOnlyList<(string Label, decimal Amount, string? Route)> parts;
        decimal total;
        if (Kind == BreakdownKind.Spending)
        {
            var figures = books.Figures.TopExpenseCategories.First(c => c.PeriodKey == key);
            parts = figures.Categories.Select(c => (c.Name, c.Amount, (string?)CategoryRoute(c.Name, key))).ToList();
            total = figures.Total;
            HeroLabel = "Spending {0}".TranslateFormat(phrase);
            HeroCaption = "Before tax, as your income statement counts it".Translate();
            Note = figures.Pending ? "Some expenses wait for an exchange rate, so these figures may change.".Translate() : null;
        }
        else
        {
            var sales = SalesByCustomer(books, period!);
            parts = sales.Customers.Select(c => (c.Name, c.Amount, c.CustomerId is null ? null : (string?)Routes.Customer(c.CustomerId))).ToList();
            total = sales.Total;
            HeroLabel = "Sales {0}".TranslateFormat(phrase);
            HeroCaption = sales.Count == 0 ? null : InsightsFormat.Count(sales.Count, "From 1 customer, tax included".Translate(), "From {0} customers, tax included".Translate());
            Note = sales.PendingCount == 0 ? null
                : sales.PendingCount == 1 ? "One sale waits for an exchange rate, so it isn't counted yet.".Translate()
                : "{0} sales wait for an exchange rate, so they aren't counted yet.".TranslateFormat(sales.PendingCount);
        }

        var restLabel = Kind == BreakdownKind.Spending ? "Everything else".Translate() : "Everyone else".Translate();
        var ofWhat = Kind == BreakdownKind.Spending ? "spending" : "sales";
        Items = Meters(parts, total, ShowAll, restLabel, ofWhat);
        HasItems = Items.Count > 0 && total > 0;
        HeroAmount = total;
        ShowEmpty = !HasItems;
        EmptyTitle = Kind == BreakdownKind.Spending ? "No spending {0}".TranslateFormat(phrase) : "No sales {0}".TranslateFormat(phrase);
        ShowAllText = parts.Count <= TopCount ? null
            : ShowAll ? "Show the top five".Translate()
            : "Show all {0}".TranslateFormat(Math.Min(parts.Count, MostShown));
    }
}
