using System.Collections.ObjectModel;
using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Funds page: each fund's balance at the start of the year, what came in and went out of it, and what it holds now.</summary>
public partial class FundsPageViewModel : SortablePageViewModelBase
{
    private readonly NonprofitHubViewModel? _hub;
    private readonly List<FundDisplayItem> _all = [];
    private bool _refillingYears;

    public FundsPageViewModel(NonprofitHubViewModel? hub = null)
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

    public FundsTableColumnWidths ColumnWidths => App.FundsColumnWidths;

    public ObservableCollection<int> AvailableYears { get; } = [];

    [ObservableProperty]
    private int? _selectedYear;

    partial void OnSelectedYearChanged(int? value)
    {
        if (value.HasValue && !_refillingYears)
            Load();
    }

    [ObservableProperty]
    private string _totalText = string.Empty;

    [ObservableProperty]
    private string _generalText = string.Empty;

    [ObservableProperty]
    private string _generalChangeText = string.Empty;

    [ObservableProperty]
    private string _restrictedText = string.Empty;

    [ObservableProperty]
    private string _restrictedCountText = string.Empty;

    [ObservableProperty]
    private string _endowmentText = string.Empty;

    [ObservableProperty]
    private string _endowmentNote = string.Empty;

    [ObservableProperty]
    private string _openingHeader = string.Empty;

    [ObservableProperty]
    private string _closingHeader = string.Empty;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value) => DebounceSearch(() =>
    {
        CurrentPage = 1;
        Filter();
    });

    public BatchObservableCollection<FundDisplayItem> Funds { get; } = [];

    protected override void OnSortOrPageChanged() => Filter();

    public void Load()
    {
        _all.Clear();
        if (App.CompanyManager?.CompanyData is not { } data)
        {
            Funds.Clear();
            return;
        }

        var today = NonprofitPack.Today;
        RefillYears(data, today.Year);
        var year = SelectedYear ?? today.Year;
        var from = new DateTime(year, 1, 1);
        var to = new DateTime(year, 12, 31);
        var ledger = new NonprofitLedger(data);

        var activity = ledger.Books.Funds.Where(f => !f.IsClosed).Select(f => ledger.Activity(f, from, to)).ToList();
        _all.AddRange(activity.Select(a => new FundDisplayItem(a)));

        var general = activity.Where(a => a.Fund.Kind == FundKind.Unrestricted).ToList();
        var restricted = activity.Where(a => a.Fund.Kind == FundKind.Restricted).ToList();
        var endowment = activity.Where(a => a.Fund.Kind == FundKind.Endowment).ToList();
        TotalText = CurrencyService.Format(activity.Sum(a => a.Closing));
        GeneralText = CurrencyService.Format(general.Sum(a => a.Closing));
        var change = general.Sum(a => a.Closing - a.Opening);
        GeneralChangeText = year == today.Year
            ? "{0} {1} this year".TranslateFormat(change >= 0 ? "+" : "-", CurrencyService.Format(Math.Abs(change)))
            : "{0} {1} in {2}".TranslateFormat(change >= 0 ? "+" : "-", CurrencyService.Format(Math.Abs(change)), year);
        RestrictedText = CurrencyService.Format(restricted.Sum(a => a.Closing));
        RestrictedCountText = restricted.Count == 1 ? "1 fund held for a purpose".Translate() : "{0} funds held for a purpose".TranslateFormat(restricted.Count);
        EndowmentText = CurrencyService.Format(endowment.Sum(a => a.Closing));
        EndowmentNote = "Its income goes to the general fund".Translate();
        OpeningHeader = "Start of {0}".TranslateFormat(year);
        ClosingHeader = year == today.Year ? "Balance".Translate() : "End of {0}".TranslateFormat(year);
        Filter();
    }

    private void RefillYears(CompanyData data, int thisYear)
    {
        var years = data.Revenues.Select(r => r.Date.Year).Concat(data.Expenses.Select(e => e.Date.Year)).Append(thisYear)
            .Distinct().OrderDescending().ToList();
        if (years.SequenceEqual(AvailableYears))
            return;
        var keep = SelectedYear ?? thisYear;
        _refillingYears = true;
        AvailableYears.Clear();
        foreach (var year in years)
            AvailableYears.Add(year);
        SelectedYear = years.Contains(keep) ? keep : thisYear;
        _refillingYears = false;
    }

    private void Filter()
    {
        var list = _all;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, f => [f.Name, f.Purpose, f.TypeText]).ToList();
        Funds.ReplaceAll(Paginate(list, "fund", "funds"));
    }

    [RelayCommand]
    private void AddFund()
    {
        if (NonprofitPlan.Allows())
            _hub?.Fund.OpenNew();
    }

    [RelayCommand]
    private void EditFund(FundDisplayItem? item)
    {
        if (item != null && NonprofitPlan.Allows())
            _hub?.Fund.OpenEdit(item.Fund, SelectedYear ?? NonprofitPack.Today.Year);
    }

    /// <summary>Moves money between funds on the books, such as a restriction that has been met.</summary>
    [RelayCommand]
    private void MoveMoney()
    {
        if (NonprofitPlan.Allows())
            _hub?.Transfer.Open(SelectedYear ?? NonprofitPack.Today.Year);
    }

    [RelayCommand]
    private void OpenSetup()
    {
        if (NonprofitPlan.Allows())
            _hub?.Setup.Open();
    }

    [RelayCommand]
    private void OpenStatement()
    {
        if (NonprofitPlan.Allows())
            App.NavigationService?.NavigateTo("Reports",
                new ReportTemplateRequest(Core.Models.Reports.ReportTemplateFactory.TemplateNames.StatementOfActivities));
    }
}

/// <summary>One fund in the Funds table.</summary>
public class FundDisplayItem(FundActivity activity)
{
    public Fund Fund => activity.Fund;

    public string Name => Fund.Name;

    public string TypeText => TypeName(Fund.Kind);

    public static string TypeName(FundKind kind) => kind switch
    {
        FundKind.Restricted => "Restricted".Translate(),
        FundKind.Endowment => "Endowment".Translate(),
        _ => "Unrestricted".Translate()
    };

    public bool IsRestricted => Fund.Kind == FundKind.Restricted;

    public bool IsEndowment => Fund.Kind == FundKind.Endowment;

    public bool IsUnrestricted => Fund.Kind == FundKind.Unrestricted;

    public string Purpose => Fund.Purpose ?? string.Empty;

    public string OpeningText => CurrencyService.Format(activity.Opening);

    // Transfers count with what came in and went out, so each row adds up to its balance.
    public string ReceivedText => activity.Income + activity.TransfersIn == 0 ? "-" : CurrencyService.Format(activity.Income + activity.TransfersIn);

    public string SpentText => activity.Spent + activity.TransfersOut == 0 ? "-" : CurrencyService.Format(activity.Spent + activity.TransfersOut);

    public string BalanceText => CurrencyService.Format(activity.Closing);

    /// <summary>How far a fund raising toward a goal has come, such as "$32,945.00 of $40,000.00".</summary>
    public string GoalText => Fund.Goal is { } goal ? "{0} of {1} goal".TranslateFormat(CurrencyService.Format(activity.Closing), CurrencyService.Format(goal)) : string.Empty;

    public bool HasGoal => Fund.Goal.HasValue;
}
