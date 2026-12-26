using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

public enum ReportKind { ProfitAndLoss, BalanceSheet }

/// <summary>A label over a figure under the hero, such as "Total revenue" over "$140,342.38".</summary>
public sealed record ReportFact(string Label, string? Amount);

/// <summary>The profit and loss or the balance sheet for one of the periods the computer sent, shown as it wrote it.</summary>
public sealed partial class ReportTableViewModel : InsightsViewModel
{
    private string _period;

    public ReportTableViewModel(ReportKind kind, string? period = null, IBooksHub? hub = null) : base(hub)
    {
        Kind = kind;
        _period = period ?? PeriodMemory.Load();
        Title = kind == ReportKind.ProfitAndLoss ? "Profit and loss".Translate() : "Balance sheet".Translate();
        Rebuild();
    }

    public ReportKind Kind { get; }

    public string Title { get; }

    /// <summary>The period shown, which falls back to this year when the books have no report for the one asked for.</summary>
    [ObservableProperty]
    public partial string Period { get; private set; } = SnapPeriodKeys.ThisYear;

    [ObservableProperty]
    public partial string PeriodText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RangeText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasReport { get; private set; }

    [ObservableProperty]
    public partial bool ShowNoReport { get; private set; }

    [ObservableProperty]
    public partial string HeroLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? HeroText { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<ReportFact> Facts { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ReportSection> Sections { get; private set; } = [];

    [ObservableProperty]
    public partial string? Footnote { get; private set; }

    /// <summary>Set when the report is in another currency because an exchange rate is still on its way.</summary>
    [ObservableProperty]
    public partial string? CurrencyNote { get; private set; }

    /// <summary>The periods the computer sent this report for, in the usual order.</summary>
    public IReadOnlyList<string> Periods =>
        Snapshot is { } books
            ? SnapPeriodKeys.All.Where(k => books.Figures.Reports.Any(r => r.PeriodKey == k)).ToList()
            : [];

    protected override void OnBooksChanged() => Rebuild();

    public override void OnNavigatedTo(RouteRequest request)
    {
        if (request.Get("period") is { Length: > 0 } period && period != _period)
        {
            _period = period;
            Rebuild();
        }
    }

    /// <summary>Shows another period and remembers it for the other reports.</summary>
    public void ShowPeriod(string period)
    {
        _period = period;
        PeriodMemory.Save(period);
        Rebuild();
    }

    [RelayCommand]
    private async Task PickPeriodAsync()
    {
        if (Snapshot is not { } books)
            return;
        var choices = Periods
            .Select(k => books.Figures.Reports.First(r => r.PeriodKey == k))
            .Select(r => new Choice(r.PeriodKey, InsightsFormat.PeriodName(r.PeriodKey), RangeFor(r)))
            .ToList();
        if (await ChoiceSheet.PickAsync("Period".Translate(), choices, Period) is { } picked && picked != Period)
            ShowPeriod(picked);
    }

    private void Rebuild()
    {
        UpdateNotice();
        var books = Snapshot;
        var set = books?.Figures.Reports.FirstOrDefault(r => r.PeriodKey == _period)
            ?? books?.Figures.Reports.FirstOrDefault(r => r.PeriodKey == SnapPeriodKeys.ThisYear)
            ?? books?.Figures.Reports.FirstOrDefault();
        var table = set is null ? null : Kind == ReportKind.ProfitAndLoss ? set.ProfitAndLoss : set.BalanceSheet;
        HasReport = table is { Rows.Count: > 0 };
        ShowNoReport = books is not null && !HasReport;
        if (set is null || table is null || !HasReport)
        {
            Sections = [];
            Facts = [];
            HeroText = null;
            Footnote = null;
            CurrencyNote = null;
            PeriodText = InsightsFormat.PeriodName(_period);
            RangeText = string.Empty;
            return;
        }

        Period = set.PeriodKey;
        PeriodText = InsightsFormat.PeriodName(set.PeriodKey);
        RangeText = RangeFor(set);
        var company = CompanyCurrency;
        var currency = InsightsFormat.CurrencyFor(table.Currency, company);
        CurrencyNote = currency == company ? null : "Amounts are in {0} while an exchange rate is on its way to your computer.".TranslateFormat(currency.Code);
        Footnote = string.IsNullOrWhiteSpace(table.Footnote) ? null : table.Footnote;
        Sections = ReportLayout.Group(table);

        var keyTotals = ReportLayout.KeyTotals(table);
        if (Kind == ReportKind.ProfitAndLoss)
        {
            var bottom = ReportLayout.GrandTotal(table);
            var loss = bottom?.Value < 0;
            HeroLabel = loss ? "Loss {0}".TranslateFormat(InsightsFormat.PeriodPhrase(set.PeriodKey)) : "Profit {0}".TranslateFormat(InsightsFormat.PeriodPhrase(set.PeriodKey));
            HeroText = Hero(bottom, currency);
            Facts = keyTotals.Select(Fact).ToList();
        }
        else
        {
            var first = keyTotals.FirstOrDefault();
            HeroLabel = first is null ? "Balance".Translate() : InsightsFormat.SentenceCase(first.Label);
            HeroText = Hero(first, currency);
            Facts = keyTotals.Skip(1).Select(Fact).ToList();
        }
    }

    private static ReportFact Fact(SnapReportRow row) => new(InsightsFormat.SentenceCase(row.Label), row.Amount);

    // The hero drops cents from a thousand up, like every hero number, while the card below keeps the computer's exact text.
    private static string? Hero(SnapReportRow? row, CurrencyInfo currency) =>
        row is null ? null
            : row.Value is { } value ? Money.Format(value, MoneyStyle.Headline, MoneyDirection.None, currency)
            : row.Amount;

    private string RangeFor(SnapReportSet set) =>
        Kind == ReportKind.BalanceSheet
            ? "As of {0}".TranslateFormat(InsightsFormat.DateWithYear(set.To))
            : InsightsFormat.Range(set.From, set.To);
}
