using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Grants page: every grant applied for or awarded, what has been spent of it, and the next report each funder expects.</summary>
public partial class GrantsPageViewModel : SortablePageViewModelBase
{
    /// <summary>How many days ahead a report shows as due on the page.</summary>
    public const int ReportWarningDays = 30;

    private readonly NonprofitHubViewModel? _hub;
    private readonly List<GrantDisplayItem> _all = [];

    public GrantsPageViewModel(NonprofitHubViewModel? hub = null)
    {
        _hub = hub;
        if (_hub != null)
            _hub.Changed += OnChanged;
    }

    public override void Cleanup()
    {
        base.Cleanup();
        Plan.Dispose();
        if (_hub != null)
            _hub.Changed -= OnChanged;
    }

    public NonprofitPlan Plan { get; } = new();

    private void OnChanged(object? sender, EventArgs e) => Load();

    protected override void OnLanguageChanged(object? sender, LanguageChangedEventArgs e) => Load();

    public GrantsTableColumnWidths ColumnWidths => App.GrantsColumnWidths;

    [ObservableProperty]
    private string _activeText = string.Empty;

    [ObservableProperty]
    private string _activeAmountText = string.Empty;

    [ObservableProperty]
    private string _leftText = string.Empty;

    [ObservableProperty]
    private string _nextReportText = string.Empty;

    [ObservableProperty]
    private string _nextReportDetail = string.Empty;

    [ObservableProperty]
    private string _appliedText = string.Empty;

    [ObservableProperty]
    private string _appliedDetail = string.Empty;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value) => DebounceSearch(() =>
    {
        CurrentPage = 1;
        Filter();
    });

    public BatchObservableCollection<GrantDisplayItem> Grants { get; } = [];

    protected override void OnSortOrPageChanged() => Filter();

    public void Load()
    {
        _all.Clear();
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            Grants.Clear();
            return;
        }

        var today = NonprofitPack.Today;
        var ledger = new NonprofitLedger(data);
        _all.AddRange(ledger.Books.Grants
            .OrderBy(g => g.Stage is GrantStage.Closed or GrantStage.Declined)
            .ThenBy(g => g.Stage == GrantStage.Applied)
            .ThenBy(g => g.StartDate)
            .Select(g => new GrantDisplayItem(ledger, g, today)));

        var running = _all.Where(g => g.IsRunning).ToList();
        ActiveText = running.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        ActiveAmountText = "{0} awarded".TranslateFormat(CurrencyService.Format(running.Sum(g => g.Grant.Amount)));
        LeftText = CurrencyService.Format(running.Sum(g => g.Left));

        var next = ledger.Books.Grants.Where(g => g.Stage == GrantStage.Awarded)
            .SelectMany(g => g.Reports.Where(r => r.SentOn == null).Select(r => (Grant: g, Report: r)))
            .OrderBy(x => x.Report.DueDate).FirstOrDefault();
        NextReportText = next.Report == null ? "None".Translate() : DateFormatService.Format(next.Report.DueDate);
        NextReportDetail = next.Report == null ? string.Empty : "{0}, {1}".TranslateFormat(next.Grant.Name, GrantDisplayItem.ReportName(next.Report));

        var applied = ledger.Books.Grants.Where(g => g.Stage == GrantStage.Applied).ToList();
        AppliedText = CurrencyService.Format(applied.Sum(g => g.Amount));
        AppliedDetail = applied.Count == 1 ? "1 application waiting".Translate() : "{0} applications waiting".TranslateFormat(applied.Count);
        Filter();
    }

    private void Filter()
    {
        var list = _all;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, g => [g.Name, g.FunderText, g.FundText]).ToList();
        Grants.ReplaceAll(Paginate(list, "grant", "grants"));
    }

    [RelayCommand]
    private void AddGrant()
    {
        if (NonprofitPlan.Allows())
            _hub?.Grant.OpenNew();
    }

    [RelayCommand]
    private void EditGrant(GrantDisplayItem? item)
    {
        if (item != null && NonprofitPlan.Allows())
            _hub?.Grant.OpenEdit(item.Grant, 0);
    }

    [RelayCommand]
    private void OpenBudget(GrantDisplayItem? item)
    {
        if (item != null && NonprofitPlan.Allows())
            _hub?.Grant.OpenEdit(item.Grant, GrantModalViewModel.BudgetTab);
    }
}

/// <summary>One grant in the Grants table.</summary>
public class GrantDisplayItem
{
    public GrantDisplayItem(NonprofitLedger ledger, Grant grant, DateTime today)
    {
        Grant = grant;
        FunderText = ledger.Data.GetCustomer(grant.FunderId)?.Name ?? string.Empty;
        FundText = ledger.Fund(grant.FundId)?.Name ?? string.Empty;
        var due = grant.Reports.Where(r => r.SentOn == null).OrderBy(r => r.DueDate).FirstOrDefault();
        IsRunning = grant.Stage == GrantStage.Awarded && grant.StartDate.Date <= today && (grant.EndDate.Date >= today || due != null);
        var spent = grant.Stage == GrantStage.Awarded ? ledger.SpentOn(grant, grant.StartDate, today) : 0;
        Left = grant.Stage == GrantStage.Awarded ? grant.Amount - spent : 0;
        SpentText = grant.Stage == GrantStage.Awarded && grant.StartDate.Date <= today ? CurrencyService.Format(spent) : "-";
        LeftText = grant.Stage == GrantStage.Awarded ? CurrencyService.Format(Left) : "-";
        PeriodText = $"{Month(grant.StartDate)} - {Month(grant.EndDate)}";

        switch (grant.Stage)
        {
            case GrantStage.Applied:
                StatusText = grant.DecisionExpected is { } decision
                    ? "Applied, decision {0}".TranslateFormat(Day(decision))
                    : "Applied".Translate();
                IsInfo = true;
                break;
            case GrantStage.Declined:
                StatusText = "Declined".Translate();
                IsNeutral = true;
                break;
            case GrantStage.Closed:
                StatusText = "Closed".Translate();
                IsNeutral = true;
                break;
            default:
                if (grant.StartDate.Date > today)
                {
                    StatusText = "Starts {0}".TranslateFormat(DateFormatService.Format(grant.StartDate));
                    IsInfo = true;
                }
                else if (due != null && due.DueDate.Date < today)
                {
                    StatusText = "Report overdue".Translate();
                    IsDanger = true;
                }
                else if (due != null && due.DueDate.Date <= today.AddDays(GrantsPageViewModel.ReportWarningDays))
                {
                    StatusText = "Report due {0}".TranslateFormat(Day(due.DueDate));
                    IsWarning = true;
                }
                else if (grant.EndDate.Date < today)
                {
                    StatusText = due != null ? "Ended, report due {0}".TranslateFormat(Day(due.DueDate)) : "Ended".Translate();
                    IsInfo = due != null;
                    IsNeutral = due == null;
                }
                else
                {
                    StatusText = "Active".Translate();
                    IsSuccess = true;
                }
                break;
        }
    }

    // A table cell has room for a month and day; the report's full date is in the grant window.
    private static string Day(DateTime date) => date.ToString("MMM d", System.Globalization.CultureInfo.CurrentCulture);

    private static string Month(DateTime date) => date.ToString("MMM yyyy", System.Globalization.CultureInfo.CurrentCulture);

    public static string ReportName(GrantReport report) => report.Kind == GrantReportKind.Final ? "final report".Translate() : "interim report".Translate();

    public Grant Grant { get; }

    public string Name => Grant.Name;

    public string FunderText { get; }

    public string FundText { get; }

    public string AmountText => CurrencyService.Format(Grant.Amount);

    public string PeriodText { get; }

    public string SpentText { get; }

    public decimal Left { get; }

    public string LeftText { get; }

    public bool IsRunning { get; }

    public string StatusText { get; } = string.Empty;

    public bool IsSuccess { get; }

    public bool IsWarning { get; }

    public bool IsDanger { get; }

    public bool IsInfo { get; }

    public bool IsNeutral { get; }
}
