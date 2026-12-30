using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One report on the hub: its name, a headline figure from the computer and a line saying what the figure is.</summary>
public sealed record ReportTile(string Route, string Name, decimal? Amount, string? Value, string Caption, string? PillText = null, PillKind PillKind = PillKind.Warning);

/// <summary>The reports hub: a tile for each report with a figure to preview it, the sales tax summary and links to mileage and payroll.</summary>
public sealed partial class ReportsViewModel : InsightsViewModel
{
    public ReportsViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial IReadOnlyList<ReportTile> Tiles { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasBooks { get; private set; }

    [ObservableProperty]
    public partial SalesTaxCard? SalesTax { get; private set; }

    [ObservableProperty]
    public partial bool ShowMileage { get; private set; }

    [ObservableProperty]
    public partial string? MileageText { get; private set; }

    [ObservableProperty]
    public partial bool ShowPayroll { get; private set; }

    [ObservableProperty]
    public partial decimal? PayrollAmount { get; private set; }

    [ObservableProperty]
    public partial string? PayrollMeta { get; private set; }

    public bool ShowRecords => ShowMileage || ShowPayroll;

    public bool ShowRecordsDivider => ShowMileage && ShowPayroll;

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void OpenTile(ReportTile? tile)
    {
        if (tile is not null)
            Open(tile.Route);
    }

    [RelayCommand]
    private void OpenSalesTax() => Open("salestax");

    [RelayCommand]
    private void OpenMileage() => Open("mileage");

    [RelayCommand]
    private void OpenPayroll() => Open("payroll");

    private void Rebuild()
    {
        UpdateNotice();
        HasBooks = Snapshot is not null;
        if (Snapshot is not { } books)
        {
            Tiles = [];
            SalesTax = null;
            ShowMileage = ShowPayroll = false;
            OnPropertyChanged(nameof(ShowRecords));
        OnPropertyChanged(nameof(ShowRecordsDivider));
            return;
        }

        var company = CurrencyInfo.From(books.Company.Currency);
        var year = books.Figures.Reports.FirstOrDefault(r => r.PeriodKey == SnapPeriodKeys.ThisYear);
        var thisYear = books.Figures.Periods.FirstOrDefault(p => p.Key == SnapPeriodKeys.ThisYear);
        var tiles = new List<ReportTile>();

        var bottom = year is null ? null : ReportLayout.GrandTotal(year.ProfitAndLoss);
        var profit = bottom?.Value ?? thisYear?.NetProfit;
        tiles.Add(new ReportTile("reports/profit-loss", "Profit and loss".Translate(), profit, bottom?.Value is null ? bottom?.Amount : null,
            profit < 0 ? "Loss this year".Translate() : "Profit this year".Translate()));

        var equity = year?.BalanceSheet.Rows.LastOrDefault(r => r.Kind == SnapReportRowKind.Total);
        tiles.Add(new ReportTile("reports/balance-sheet", "Balance sheet".Translate(), equity?.Value, equity?.Value is null ? equity?.Amount : null,
            equity is null ? "What you own and owe".Translate() : "{0}, {1}".TranslateFormat(InsightsFormat.SentenceCase(equity.Label), DateText.Short(year!.To))));

        var months = CashFlowViewModel.LastTwelve(books.Figures.CashFlow);
        decimal? net = months.Count == 0 ? null : months.Sum(m => m.MoneyIn - m.MoneyOut);
        tiles.Add(new ReportTile("reports/cash-flow", "Cash flow".Translate(), net, null, "Net, last 12 months".Translate()));

        var spending = books.Figures.TopExpenseCategories.FirstOrDefault(c => c.PeriodKey == SnapPeriodKeys.ThisYear);
        tiles.Add(new ReportTile("reports/spending", "Spending".Translate(), spending?.Total, null,
            "Spent this year".Translate()));

        var sales = thisYear is null ? null : BreakdownViewModel.SalesByCustomer(books, thisYear);
        tiles.Add(new ReportTile("reports/sales", "Sales by customer".Translate(), sales?.Total, null,
            sales is null || sales.Count == 0 ? "This year".Translate() : InsightsFormat.Count(sales.Count, "From 1 customer".Translate(), "From {0} customers".Translate())));

        var owed = books.Figures.Receivables;
        tiles.Add(new ReportTile("reports/receivables", "Who owes you".Translate(), owed.Outstanding, null,
            InsightsFormat.Count(owed.OutstandingCount, "1 invoice".Translate(), "{0} invoices".Translate()),
            owed.OverdueCount > 0 ? "{0} overdue".TranslateFormat(owed.OverdueCount) : null, PillKind.Critical));
        Tiles = tiles;

        SalesTax = SalesTaxViewModel.BuildCards(books, company, DateText.Today).FirstOrDefault();

        ShowMileage = books.Company.Features.Mileage;
        var today = DateText.Today;
        var distance = books.Lists.Trips.Where(t => t.Date.Year == today.Year).Sum(t => t.Distance);
        MileageText = InsightsFormat.Distance(distance, books.Company.MileageUnit);

        ShowPayroll = books.Company.Features.Payroll && (books.Lists.PayRuns.Count > 0 || books.Lists.Employees.Count > 0);
        var latest = books.Lists.PayRuns.Where(r => r.Status == "Approved").OrderByDescending(r => r.PayDate).FirstOrDefault();
        PayrollAmount = latest?.TotalNetPay;
        PayrollMeta = latest is null ? null : "Paid {0}".TranslateFormat(DateText.Short(latest.PayDate));
        OnPropertyChanged(nameof(ShowRecords));
        OnPropertyChanged(nameof(ShowRecordsDivider));
    }
}
