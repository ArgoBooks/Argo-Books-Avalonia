using System.Globalization;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One month on a location's Royalties page.</summary>
public sealed class RoyaltyMonthRow
{
    public DateTime Month { get; init; }

    public string MonthText { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string GrossSales { get; init; } = string.Empty;

    public string Royalty { get; init; } = string.Empty;

    public string AdFund { get; init; } = string.Empty;

    public string Technology { get; init; } = string.Empty;

    public string Tax { get; init; } = string.Empty;

    public string Total { get; init; } = string.Empty;

    public string StatusText { get; init; } = string.Empty;

    public bool IsReady { get; init; }

    public bool IsSent { get; init; }

    public bool IsPaid { get; init; }

    public bool IsOpenMonth { get; init; }

    public bool CanSend => IsReady;
}

/// <summary>A location's Royalties page: each month's sales and the fees owed on them, and whether the month's report has gone to head office.</summary>
public partial class RoyaltiesPageViewModel : SortablePageViewModelBase
{
    private readonly FranchiseHubViewModel? _hub;
    private readonly List<RoyaltyMonthRow> _all = [];

    public RoyaltiesPageViewModel(FranchiseHubViewModel? hub = null)
    {
        _hub = hub;
        PageSize = 25;
        if (_hub != null)
            _hub.Changed += OnChanged;
    }

    public override void Cleanup()
    {
        base.Cleanup();
        if (_hub != null)
            _hub.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Load();

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => Load();

    public RoyaltiesTableColumnWidths ColumnWidths => App.RoyaltiesColumnWidths;

    [ObservableProperty] private bool _hasReadyReport;
    [ObservableProperty] private string _bannerTitle = string.Empty;
    [ObservableProperty] private string _bannerText = string.Empty;
    [ObservableProperty] private string _salesLabel = string.Empty;
    [ObservableProperty] private string _salesText = string.Empty;
    [ObservableProperty] private string _salesDetail = string.Empty;
    [ObservableProperty] private string _feesLabel = string.Empty;
    [ObservableProperty] private string _feesText = string.Empty;
    [ObservableProperty] private string _feesDetail = string.Empty;
    [ObservableProperty] private string _ratesText = string.Empty;
    [ObservableProperty] private string _ratesDetail = string.Empty;
    [ObservableProperty] private string _dueText = string.Empty;
    [ObservableProperty] private string _dueDetail = string.Empty;
    [ObservableProperty] private string _royaltyHeader = string.Empty;
    [ObservableProperty] private string _adFundHeader = string.Empty;
    [ObservableProperty] private string _technologyHeader = string.Empty;
    [ObservableProperty] private string _taxHeader = string.Empty;

    private DateTime? _readyMonth;

    public BatchObservableCollection<RoyaltyMonthRow> Rows { get; } = [];

    protected override void OnSortOrPageChanged() => Rows.ReplaceAll(Paginate(_all, "month", "months"));

    public void Load()
    {
        _all.Clear();
        var data = App.CompanyManager?.CompanyData;
        if (FranchiseHubViewModel.LinkOf(data) is not { } link || data == null)
        {
            Rows.Clear();
            return;
        }
        var today = FranchiseHubViewModel.Today;
        var template = link.Template;
        string FeeName(string key) => template.Fees.FirstOrDefault(f => f.Key == key)?.Name ?? key;
        RoyaltyHeader = FeeName(FranchiseFeeKeys.Royalty);
        AdFundHeader = FeeName(FranchiseFeeKeys.AdFund);
        TechnologyHeader = FeeName(FranchiseFeeKeys.Technology);
        TaxHeader = RoyaltyCalculator.TaxNameFor(link.Province);

        var thisMonth = new DateTime(today.Year, today.Month, 1);
        var reports = new List<MonthlyReport>();
        for (var month = FirstMonth(data, thisMonth); month <= thisMonth; month = month.AddMonths(1))
            reports.Add(MonthlyReportBuilder.Build(data, link, month));

        _readyMonth = null;
        foreach (var report in reports.OrderByDescending(r => r.Month))
        {
            var sent = link.Sent.FirstOrDefault(s => s.Month.Year == report.Month.Year && s.Month.Month == report.Month.Month);
            var open = report.Month == thisMonth;
            var due = RoyaltyCalculator.ReportDue(template, report.Month);
            string status;
            if (open)
                status = "Month not over".Translate();
            else if (sent == null)
                status = "Ready to send, due {0}".TranslateFormat(FranchiseText.Day(due));
            else if (sent.ExpenseId != null)
                status = "Sent {0} · paid {1}".TranslateFormat(FranchiseText.Day(sent.SentAt), FranchiseText.Day(report.PaymentDate));
            else
                status = "Sent {0} · debit {1}".TranslateFormat(FranchiseText.Day(sent.SentAt), FranchiseText.Day(report.PaymentDate));
            if (!open && sent == null)
                _readyMonth ??= report.Month;

            var last = open ? today.AddDays(-1) : report.Month.AddMonths(1).AddDays(-1);
            _all.Add(new RoyaltyMonthRow
            {
                Month = report.Month,
                MonthText = FranchiseText.Month(report.Month),
                Detail = open
                    ? "So far, to {0}".TranslateFormat(FranchiseText.Day(last))
                    : "{0} to {1}".TranslateFormat(FranchiseText.Day(report.Month), FranchiseText.Day(last)),
                GrossSales = FranchiseText.Money(report.GrossSales),
                Royalty = FranchiseText.Money(report.Fee(FranchiseFeeKeys.Royalty)),
                AdFund = FranchiseText.Money(report.Fee(FranchiseFeeKeys.AdFund)),
                Technology = FranchiseText.Money(report.Fee(FranchiseFeeKeys.Technology)),
                Tax = FranchiseText.Money(report.SalesTax),
                Total = FranchiseText.Money(report.Total),
                StatusText = status,
                IsOpenMonth = open,
                IsReady = !open && sent == null,
                IsSent = sent != null && sent.ExpenseId == null,
                IsPaid = sent?.ExpenseId != null
            });
        }

        var shown = reports.Where(r => r.Month < thisMonth).OrderByDescending(r => r.Month).FirstOrDefault() ?? reports.LastOrDefault();
        if (shown != null)
        {
            var name = shown.Month.ToString("MMMM", CultureInfo.CurrentCulture);
            SalesLabel = "{0} gross sales".TranslateFormat(name);
            SalesText = FranchiseText.Money(shown.GrossSales);
            SalesDetail = "What the fees are worked out on".Translate();
            FeesLabel = "{0} fees".TranslateFormat(name);
            FeesText = FranchiseText.Money(shown.Total);
            FeesDetail = link.Agreement.Collection == FeeCollection.PreAuthorizedDebit
                ? (shown.PaymentDate.Date > today.Date ? "Debit on {0} from ••{1}" : "Debited {0} from ••{1}").TranslateFormat(FranchiseText.Day(shown.PaymentDate), link.Agreement.AccountEnding ?? "-")
                : "Due {0}".TranslateFormat(FranchiseText.Day(shown.PaymentDate));
        }

        var royalty = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.Royalty);
        var adFund = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.AdFund);
        var technology = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.Technology);
        RatesText = royalty == null ? "-" : adFund == null
            ? FranchiseText.Percent(link.Agreement.FeeFor(royalty).Rate)
            : "{0} + {1}".TranslateFormat(FranchiseText.Percent(link.Agreement.FeeFor(royalty).Rate), FranchiseText.Percent(link.Agreement.FeeFor(adFund).Rate));
        RatesDetail = technology == null
            ? "Royalty and {0}".TranslateFormat(FeeName(FranchiseFeeKeys.AdFund).ToLowerInvariant())
            : "Plus {0} a month for technology".TranslateFormat(FranchiseText.Money(link.Agreement.FeeFor(technology).Rate));

        if (_readyMonth is { } ready)
        {
            var due = RoyaltyCalculator.ReportDue(template, ready);
            var days = (due.Date - today.Date).Days;
            var monthName = ready.ToString("MMMM", CultureInfo.CurrentCulture);
            var headOffice = template.SystemName + " " + "head office".Translate();
            HasReadyReport = true;
            BannerTitle = "{0}'s report is ready".TranslateFormat(monthName);
            BannerText = "Check it and send it to {0} by {1}. Your books up to {2} lock once it goes.".TranslateFormat(
                headOffice, due.ToString("dddd, MMMM d", CultureInfo.CurrentCulture), FranchiseText.Day(ready.AddMonths(1).AddDays(-1)));
            DueText = FranchiseText.Day(due);
            DueDetail = days switch
            {
                < 0 => "{0}'s report, {1} late".TranslateFormat(monthName, -days == 1 ? "1 day".Translate() : "{0} days".TranslateFormat(-days)),
                0 => "{0}'s report, due today".TranslateFormat(monthName),
                1 => "{0}'s report, due tomorrow".TranslateFormat(monthName),
                _ => "{0}'s report, in {1} days".TranslateFormat(monthName, days)
            };
        }
        else
        {
            HasReadyReport = false;
            var next = RoyaltyCalculator.ReportDue(template, thisMonth);
            DueText = FranchiseText.Day(next);
            DueDetail = "{0}'s report".TranslateFormat(thisMonth.ToString("MMMM", CultureInfo.CurrentCulture));
        }

        OnSortOrPageChanged();
    }

    private static DateTime FirstMonth(CompanyData data, DateTime thisMonth)
    {
        var first = data.Revenues.Select(r => r.Date).Concat(data.Expenses.Select(e => e.Date)).DefaultIfEmpty(thisMonth).Min();
        return new DateTime(first.Year, first.Month, 1);
    }

    [RelayCommand]
    private void ReviewReady()
    {
        if (_readyMonth is { } month)
            _hub?.Statement.Open(month);
    }

    [RelayCommand]
    private void OpenStatement(RoyaltyMonthRow? row)
    {
        if (row != null)
            _hub?.Statement.Open(row.Month);
    }

    [RelayCommand]
    private void OpenTemplate() => _hub?.Template.Open(CompanyTemplateModalViewModel.AccountsTab);
}
