using System.Globalization;
using ArgoBooks.Mobile.UI.Controls.Charts;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One month in the cash flow table, newest first.</summary>
public sealed record CashFlowRow(string Month, decimal MoneyIn, decimal MoneyOut, bool IsPending)
{
    public decimal Net => MoneyIn - MoneyOut;

    public MoneyDirection Direction => Net > 0 ? MoneyDirection.In : MoneyDirection.None;

    public string? PillText => IsPending ? "Rate pending".Translate() : null;

    public bool HasDivider { get; init; }
}

/// <summary>Money in and out for the last 12 months: the chart, the totals of those months and a table of them.</summary>
public sealed partial class CashFlowViewModel : InsightsViewModel
{
    public CashFlowViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial IReadOnlyList<CashFlowPoint> Points { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CashFlowRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    [ObservableProperty]
    public partial decimal MoneyIn { get; private set; }

    [ObservableProperty]
    public partial decimal MoneyOut { get; private set; }

    [ObservableProperty]
    public partial decimal Net { get; private set; }

    [ObservableProperty]
    public partial string NetLabel { get; private set; } = "Net, last 12 months".Translate();

    [ObservableProperty]
    public partial bool HasMonths { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial bool AnyPending { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    /// <summary>The last 12 of the computer's months, oldest first, without the empty months before the books began.</summary>
    public static IReadOnlyList<SnapCashFlowMonth> LastTwelve(IReadOnlyList<SnapCashFlowMonth> months)
    {
        var recent = months.OrderBy(m => m.Month, StringComparer.Ordinal).TakeLast(12).ToList();
        var first = recent.FindIndex(m => m.MoneyIn != 0 || m.MoneyOut != 0 || m.Pending);
        return first < 0 ? [] : recent.Skip(first).ToList();
    }

    private void Rebuild()
    {
        UpdateNotice();
        var months = Snapshot is { } books ? LastTwelve(books.Figures.CashFlow) : [];
        HasMonths = months.Count > 0;
        ShowEmpty = Snapshot is not null && !HasMonths;
        AnyPending = months.Any(m => m.Pending);

        // Twelve columns leave room for one letter under each, and the callout names the whole month.
        var dates = months.Select(m => Parse(m.Month)).ToList();
        var oneLetter = months.Count > 6;
        Points = months.Select((m, i) => new CashFlowPoint(
            oneLetter ? DateText.MonthShort(dates[i])[..1] : DateText.MonthShort(dates[i]),
            m.MoneyIn, m.MoneyOut, DateText.Month(dates[i]))).ToList();

        MoneyIn = months.Sum(m => m.MoneyIn);
        MoneyOut = months.Sum(m => m.MoneyOut);
        Net = MoneyIn - MoneyOut;
        NetLabel = months.Count == 12 ? "Net, last 12 months".Translate() : InsightsFormat.Count(months.Count, "Net, last month".Translate(), "Net, last {0} months".Translate());
        Rows = months.Select((m, i) => new CashFlowRow(DateText.Month(dates[i]), m.MoneyIn, m.MoneyOut, m.Pending) { HasDivider = i > 0 })
            .Reverse()
            .ToList();
    }

    private static DateOnly Parse(string month) =>
        DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : DateText.Today;
}
