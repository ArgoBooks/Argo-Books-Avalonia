using System.Collections.ObjectModel;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A month head office can roll up.</summary>
public sealed record RollUpMonth(DateTime Month, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One location's line in the roll-up: whether its report came, its sales and fees, and whether the fees were paid.</summary>
public sealed class RollUpRow
{
    public FranchiseLocation? Location { get; init; }

    public ReceivedReport? Received { get; init; }

    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string ReportText { get; init; } = string.Empty;

    public bool ReportOk { get; init; }

    public bool ReportLate { get; init; }

    public bool ReportMissing { get; init; }

    public string GrossSales { get; init; } = "-";

    public string Royalty { get; init; } = "-";

    public string AdFund { get; init; } = "-";

    public string Technology { get; init; } = "-";

    public string Tax { get; init; } = "-";

    public string Total { get; init; } = "-";

    public string PaymentText { get; init; } = "-";

    public bool IsPaid { get; init; }

    public bool IsReturned { get; init; }

    public bool IsDue { get; init; }

    public bool HasPaymentChip => IsPaid || IsReturned || IsDue;

    public bool HasReport => Received != null;

    public bool CanRemind => Received == null && Location != null;

    public bool IsTotal { get; init; }
}

/// <summary>One location beside the others for the month, as shares of its own net sales.</summary>
public sealed class CompareRow
{
    public string Title { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string NetSales { get; init; } = "-";

    /// <summary>The bar's length in pixels, scaled to the best location's sales.</summary>
    public double Bar { get; init; }

    public string VsAverage { get; init; } = string.Empty;

    public bool IsAbove { get; init; }

    public bool IsBelow { get; init; }

    public string CostOfSales { get; init; } = "-";

    public bool CostOfSalesHigh { get; init; }

    public string Labour { get; init; } = "-";

    public bool LabourHigh { get; init; }

    public string Occupancy { get; init; } = "-";

    public bool OccupancyHigh { get; init; }

    public string Profit { get; init; } = "-";

    public bool ProfitLow { get; init; }

    public bool IsAverage { get; init; }
}

/// <summary>The royalty roll-up: every location's sales, royalties and brand fund fees for a month, who has reported and paid, and how the locations compare.</summary>
public partial class RoyaltyRollUpPageViewModel : SortablePageViewModelBase
{
    public const int RoyaltiesTab = 0;
    public const int CompareTab = 1;

    public const string CostOfSalesLine = "Cost of sales";
    public const string LabourLine = "Labour";
    public const string OccupancyLine = "Occupancy";
    public const string ProfitLine = "Location profit";

    private const double BarWidth = 120;

    private readonly FranchiseHubViewModel? _hub;
    private readonly List<RollUpRow> _rows = [];
    private bool _loading;

    public RoyaltyRollUpPageViewModel(FranchiseHubViewModel? hub = null)
    {
        _hub = hub;
        PageSize = 25;
        if (_hub != null)
            _hub.Changed += OnChanged;
    }

    /// <summary>Shows the page and asks for any reports that arrived since it was last open.</summary>
    public void Open()
    {
        Load();
        _hub?.RequestFetch();
    }

    public override void Cleanup()
    {
        base.Cleanup();
        if (_hub != null)
            _hub.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Load();

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => Load();

    public RollUpTableColumnWidths ColumnWidths => App.RollUpColumnWidths;

    public CompareTableColumnWidths CompareWidths => App.CompareColumnWidths;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRoyaltiesTab), nameof(IsCompareTab))]
    private int _selectedTab;

    public bool IsRoyaltiesTab => SelectedTab == RoyaltiesTab;

    public bool IsCompareTab => SelectedTab == CompareTab;

    public ObservableCollection<RollUpMonth> Months { get; } = [];

    [ObservableProperty]
    private RollUpMonth? _selectedMonth;

    partial void OnSelectedMonthChanged(RollUpMonth? value)
    {
        if (!_loading && value != null)
            Load();
    }

    [ObservableProperty] private string _grossSalesText = string.Empty;
    [ObservableProperty] private string _reportedText = string.Empty;
    [ObservableProperty] private string _royaltyText = string.Empty;
    [ObservableProperty] private string _royaltyDetail = string.Empty;
    [ObservableProperty] private string _adFundText = string.Empty;
    [ObservableProperty] private string _adFundDetail = string.Empty;
    [ObservableProperty] private string _owedText = string.Empty;
    [ObservableProperty] private string _owedDetail = string.Empty;

    [ObservableProperty] private string _royaltyHeader = string.Empty;
    [ObservableProperty] private string _adFundHeader = string.Empty;
    [ObservableProperty] private string _technologyHeader = string.Empty;
    [ObservableProperty] private string _tableTitle = string.Empty;

    [ObservableProperty] private string _averageSalesText = string.Empty;
    [ObservableProperty] private string _bestText = string.Empty;
    [ObservableProperty] private string _bestDetail = string.Empty;
    [ObservableProperty] private string _costOfSalesText = string.Empty;
    [ObservableProperty] private string _costOfSalesDetail = string.Empty;
    [ObservableProperty] private string _profitText = string.Empty;
    [ObservableProperty] private string _profitDetail = string.Empty;
    [ObservableProperty] private string _compareTitle = string.Empty;
    [ObservableProperty] private string _compareNote = string.Empty;

    public BatchObservableCollection<RollUpRow> Rows { get; } = [];

    [ObservableProperty]
    private RollUpRow? _totals;

    public List<CompareRow> Compare { get; private set; } = [];

    protected override void OnSortOrPageChanged() => Rows.ReplaceAll(Paginate(_rows, "location", "locations"));

    public void Load()
    {
        var data = App.CompanyManager?.CompanyData;
        var books = FranchiseHubViewModel.BooksOf(data);
        _rows.Clear();
        if (data == null || books == null)
        {
            Rows.Clear();
            return;
        }
        var today = FranchiseHubViewModel.Today;
        RefillMonths(books, today);
        var month = SelectedMonth?.Month ?? FranchisePack.LastMonth(today);
        var template = books.Template;

        string FeeName(string key) => template.Fees.FirstOrDefault(f => f.Key == key)?.Name ?? key;
        RoyaltyHeader = FeeName(FranchiseFeeKeys.Royalty);
        AdFundHeader = FeeName(FranchiseFeeKeys.AdFund);
        TechnologyHeader = FeeName(FranchiseFeeKeys.Technology);
        TableTitle = FranchiseText.Month(month);

        var due = RoyaltyCalculator.ReportDue(template, month);
        var received = new List<ReceivedReport>();
        foreach (var location in books.Locations.OrderBy(l => l.Number))
        {
            var report = books.ReportFor(location.Number, month);
            _rows.Add(report == null ? MissingRow(books, location, month, due, today) : ReceivedRow(location, report, due));
            if (report != null)
                received.Add(report);
        }

        var reports = received.Select(r => r.Report).ToList();
        Totals = new RollUpRow
        {
            IsTotal = true,
            Title = "Total".Translate(),
            Detail = "{0} of {1} reported".TranslateFormat(received.Count, books.Locations.Count),
            GrossSales = FranchiseText.Money(reports.Sum(r => r.GrossSales)),
            Royalty = FranchiseText.Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.Royalty))),
            AdFund = FranchiseText.Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.AdFund))),
            Technology = FranchiseText.Money(reports.Sum(r => r.Fee(FranchiseFeeKeys.Technology))),
            Tax = FranchiseText.Money(reports.Sum(r => r.SalesTax)),
            Total = FranchiseText.Money(reports.Sum(r => r.Total)),
            PaymentText = "{0} paid".TranslateFormat(FranchiseText.Money(received.Sum(r => HeadOfficeBooks.Paid(data, r))))
        };

        GrossSalesText = FranchiseText.Money(reports.Sum(r => r.GrossSales));
        ReportedText = "{0} of {1} locations reported".TranslateFormat(received.Count, books.Locations.Count);
        RoyaltyText = Totals.Royalty;
        var royalty = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.Royalty);
        List<decimal> rates = royalty == null ? [] : books.Locations.Select(l => l.Agreement.FeeFor(royalty).Rate).Distinct().Order().ToList();
        RoyaltyDetail = rates.Count switch
        {
            0 => royalty == null ? string.Empty : "{0} of gross sales".TranslateFormat(FranchiseText.Percent(royalty.Rate)),
            1 => "{0} of gross sales".TranslateFormat(FranchiseText.Percent(rates[0])),
            _ => "{0} to {1} of gross sales, by agreement".TranslateFormat(FranchiseText.Percent(rates[0]), FranchiseText.Percent(rates[^1]))
        };
        AdFundText = Totals.AdFund;
        var adFund = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.AdFund);
        AdFundDetail = adFund == null ? string.Empty : "{0} of gross sales, for advertising".TranslateFormat(FranchiseText.Percent(adFund.Rate));
        var returned = received.Where(r => r.Payment == ReportPayment.Returned).ToList();
        OwedText = FranchiseText.Money(received.Sum(r => HeadOfficeBooks.Owed(data, r)));
        var missing = books.Locations.Count - received.Count;
        OwedDetail = (returned.Count, missing) switch
        {
            (0, 0) => "Everything is collected".Translate(),
            (_, 0) => returned.Count == 1 ? "1 debit came back".Translate() : "{0} debits came back".TranslateFormat(returned.Count),
            (0, _) => missing == 1 ? "1 report still to come".Translate() : "{0} reports still to come".TranslateFormat(missing),
            _ => "{0} · {1} not reported".TranslateFormat(returned.Count == 1 ? "1 debit came back".Translate() : "{0} debits came back".TranslateFormat(returned.Count), missing)
        };

        LoadCompare(books, received, month);
        OnSortOrPageChanged();
    }

    private static RollUpRow ReceivedRow(FranchiseLocation location, ReceivedReport received, DateTime due)
    {
        var report = received.Report;
        var late = (received.ReceivedAt.Date - due.Date).Days;
        var how = received.Delivery == ReportDelivery.File ? "File, {0}".TranslateFormat(FranchiseText.Day(received.ReceivedAt)) : "Received {0}".TranslateFormat(FranchiseText.Day(received.ReceivedAt));
        return new RollUpRow
        {
            Location = location,
            Received = received,
            Title = location.Title,
            Detail = "{0}, {1}".TranslateFormat(location.City, location.Province),
            ReportText = late > 0 ? "{0}, {1} late".TranslateFormat(how, late == 1 ? "1 day".Translate() : "{0} days".TranslateFormat(late)) : how,
            ReportOk = late <= 0,
            ReportLate = late > 0,
            GrossSales = FranchiseText.Money(report.GrossSales),
            Royalty = FranchiseText.Money(report.Fee(FranchiseFeeKeys.Royalty)),
            AdFund = FranchiseText.Money(report.Fee(FranchiseFeeKeys.AdFund)),
            Technology = FranchiseText.Money(report.Fee(FranchiseFeeKeys.Technology)),
            Tax = FranchiseText.Money(report.SalesTax),
            Total = FranchiseText.Money(report.Total),
            PaymentText = received.Payment switch
            {
                ReportPayment.Paid => "Paid {0}".TranslateFormat(FranchiseText.Day(received.PaymentDate ?? report.PaymentDate)),
                ReportPayment.Returned => "Returned {0}".TranslateFormat(FranchiseText.Day(received.PaymentDate ?? report.PaymentDate)),
                ReportPayment.Invoiced => "Due {0}".TranslateFormat(FranchiseText.Day(report.PaymentDate)),
                _ => "Not invoiced".Translate()
            },
            IsPaid = received.Payment == ReportPayment.Paid,
            IsReturned = received.Payment == ReportPayment.Returned,
            IsDue = received.Payment is ReportPayment.Invoiced or ReportPayment.NotInvoiced
        };
    }

    private static RollUpRow MissingRow(FranchiseBooks books, FranchiseLocation location, DateTime month, DateTime due, DateTime today)
    {
        var late = (today.Date - due.Date).Days;
        var reminder = books.Reminders.Where(r => r.Location == location.Number && r.Month == month).OrderByDescending(r => r.SentAt).FirstOrDefault();
        var text = late > 0
            ? "Not sent, {0} late".TranslateFormat(late == 1 ? "1 day".Translate() : "{0} days".TranslateFormat(late))
            : "Due {0}".TranslateFormat(FranchiseText.Day(due));
        return new RollUpRow
        {
            Location = location,
            Title = location.Title,
            Detail = "{0}, {1}".TranslateFormat(location.City, location.Province),
            ReportText = reminder == null ? text : "{0} · reminded {1}".TranslateFormat(text, FranchiseText.Day(reminder.SentAt)),
            ReportMissing = late > 0,
            ReportLate = late <= 0
        };
    }

    /// <summary>The system's share of net sales for each line of the report layout, across every location that reported the month.</summary>
    public static Dictionary<string, decimal> SystemShares(FranchiseBooks books, DateTime month)
    {
        var reports = books.Reports.Where(r => r.Report.Month.Year == month.Year && r.Report.Month.Month == month.Month).Select(r => r.Report).ToList();
        var sales = reports.Sum(r => r.GrossSales);
        var shares = new Dictionary<string, decimal>();
        if (sales == 0)
            return shares;
        foreach (var line in books.Template.ReportLayout.Where(l => l.ShowShare))
            shares[line.Title] = reports.Sum(r => ReportLayoutFigures.For(books.Template, r).First(f => f.Title == line.Title).Amount) / sales;
        return shares;
    }

    private void LoadCompare(FranchiseBooks books, List<ReceivedReport> received, DateTime month)
    {
        var template = books.Template;
        var system = SystemShares(books, month);
        var reports = received.Select(r => r.Report).OrderByDescending(r => r.GrossSales).ToList();
        CompareTitle = "{0}, by net sales".TranslateFormat(FranchiseText.Month(month));
        if (reports.Count == 0)
        {
            Compare = [];
            OnPropertyChanged(nameof(Compare));
            return;
        }
        var average = reports.Average(r => r.GrossSales);
        var best = reports[0];
        var top = best.GrossSales;
        decimal Share(MonthlyReport r, string line) => ReportLayoutFigures.Share(template, r, line) ?? 0m;
        var rows = reports.Select(r =>
        {
            var location = books.Locations.First(l => l.Number == r.Location);
            var vs = average == 0 ? 0 : (r.GrossSales - average) / average;
            return new CompareRow
            {
                Title = location.Title,
                Detail = "{0}, {1}".TranslateFormat(location.City, location.Province),
                NetSales = FranchiseText.Money(r.GrossSales),
                Bar = top == 0 ? 0 : (double)(r.GrossSales / top) * BarWidth,
                VsAverage = (vs >= 0 ? "+" : "") + FranchiseText.Share(vs),
                IsAbove = vs >= 0,
                IsBelow = vs < 0,
                CostOfSales = FranchiseText.Share(Share(r, CostOfSalesLine)),
                CostOfSalesHigh = Share(r, CostOfSalesLine) - system.GetValueOrDefault(CostOfSalesLine) > 0.015m,
                Labour = FranchiseText.Share(Share(r, LabourLine)),
                LabourHigh = Share(r, LabourLine) - system.GetValueOrDefault(LabourLine) > 0.015m,
                Occupancy = FranchiseText.Share(Share(r, OccupancyLine)),
                OccupancyHigh = Share(r, OccupancyLine) - system.GetValueOrDefault(OccupancyLine) > 0.015m,
                Profit = FranchiseText.Share(Share(r, ProfitLine)),
                ProfitLow = system.GetValueOrDefault(ProfitLine) - Share(r, ProfitLine) > 0.015m
            };
        }).ToList();
        rows.Add(new CompareRow
        {
            IsAverage = true,
            Title = "System".Translate(),
            Detail = "{0} locations reported".TranslateFormat(reports.Count),
            NetSales = "{0} each".TranslateFormat(FranchiseText.Money(Math.Round(average, 2))),
            CostOfSales = FranchiseText.Share(system.GetValueOrDefault(CostOfSalesLine)),
            Labour = FranchiseText.Share(system.GetValueOrDefault(LabourLine)),
            Occupancy = FranchiseText.Share(system.GetValueOrDefault(OccupancyLine)),
            Profit = FranchiseText.Share(system.GetValueOrDefault(ProfitLine))
        });
        Compare = rows;
        OnPropertyChanged(nameof(Compare));

        AverageSalesText = FranchiseText.Money(Math.Round(average, 2));
        var bestLocation = books.Locations.First(l => l.Number == best.Location);
        BestText = FranchiseText.Money(best.GrossSales);
        BestDetail = "Best: {0}, {1}".TranslateFormat(bestLocation.Title, bestLocation.City);
        CostOfSalesText = FranchiseText.Share(system.GetValueOrDefault(CostOfSalesLine));
        var highCost = rows.Count(r => r.CostOfSalesHigh);
        CostOfSalesDetail = highCost == 0 ? "Every location within 1.5 points".Translate()
            : highCost == 1 ? "1 location more than 1.5 points over".Translate()
            : "{0} locations more than 1.5 points over".TranslateFormat(highCost);
        ProfitText = FranchiseText.Share(system.GetValueOrDefault(ProfitLine));
        var weakest = reports.OrderBy(r => Share(r, ProfitLine)).First();
        var weakestLocation = books.Locations.First(l => l.Number == weakest.Location);
        ProfitDetail = "Lowest: {0} at {1}".TranslateFormat(weakestLocation.Title, FranchiseText.Share(Share(weakest, ProfitLine)));
        CompareNote = "Shares are of each location's own net sales, and every location uses the template's accounts. Amber marks a share more than 1.5 points worse than the system's.".Translate();
    }

    private void RefillMonths(FranchiseBooks books, DateTime today)
    {
        var months = books.Reports.Select(r => new DateTime(r.Report.Month.Year, r.Report.Month.Month, 1))
            .Append(FranchisePack.LastMonth(today)).Distinct().OrderDescending().ToList();
        if (months.SequenceEqual(Months.Select(m => m.Month)))
            return;
        var keep = SelectedMonth?.Month ?? FranchisePack.LastMonth(today);
        _loading = true;
        Months.Clear();
        foreach (var month in months)
            Months.Add(new RollUpMonth(month, FranchiseText.Month(month)));
        SelectedMonth = Months.FirstOrDefault(m => m.Month == keep) ?? Months.FirstOrDefault();
        _loading = false;
    }

    [RelayCommand]
    private void OpenReport(RollUpRow? row)
    {
        if (row?.Received != null)
            _hub?.Report.Open(row.Received);
    }

    [RelayCommand]
    private void EditLocation(RollUpRow? row)
    {
        if (row?.Location != null)
            _hub?.Location.Open(row.Location);
    }

    [RelayCommand]
    private void Remind(RollUpRow? row)
    {
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        if (row?.Location == null || books == null || SelectedMonth == null)
            return;
        _hub?.RequestReminder(row.Location, SelectedMonth.Month);
    }

    [RelayCommand]
    private void AddReportFile() => _hub?.RequestReportFile();

    [RelayCommand]
    private void Print()
    {
        if (SelectedMonth != null)
            _hub?.RequestRollUpPdf(SelectedMonth.Month);
    }
}
