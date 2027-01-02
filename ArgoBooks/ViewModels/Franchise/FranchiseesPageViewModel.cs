using ArgoBooks.Controls.ColumnWidths;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One location on the Franchisees page.</summary>
public sealed class FranchiseeRow(FranchiseLocation location, FranchiseTemplate template, DateTime today)
{
    public FranchiseLocation Location => location;

    public string Title => location.Title;

    public string Place => "{0}, {1}".TranslateFormat(location.City, location.Province);

    public string LegalName => location.LegalName;

    public string Owner => location.Owner;

    public string AgreementText
    {
        get
        {
            var royalty = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.Royalty);
            var adFund = template.Fees.FirstOrDefault(f => f.Key == FranchiseFeeKeys.AdFund);
            if (royalty == null)
                return string.Empty;
            var text = "{0} royalty".TranslateFormat(FranchiseText.Percent(location.Agreement.FeeFor(royalty).Rate));
            return adFund == null ? text : "{0}, {1} {2}".TranslateFormat(text, FranchiseText.Percent(location.Agreement.FeeFor(adFund).Rate), adFund.Name.ToLowerInvariant());
        }
    }

    public bool HasOwnRates => location.Agreement.Rates.Count > 0;

    public string OwnRatesText => "Older agreement".Translate();

    public string TermText => "{0} to {1}".TranslateFormat(location.Agreement.Signed.Year, location.Agreement.TermEnds.Year);

    public bool RenewSoon => location.Agreement.TermEnds <= today.AddMonths(12);

    public string RenewText => "Renews {0}".TranslateFormat(location.Agreement.TermEnds.ToString("MMM yyyy", System.Globalization.CultureInfo.CurrentCulture));

    public string CollectionText => location.Agreement.Collection == FeeCollection.PreAuthorizedDebit
        ? "Debit from {0}".TranslateFormat("••" + (location.Agreement.AccountEnding ?? "-"))
        : "Bank transfer".Translate();

    public bool HasTemplate => location.TemplateVersion != null;

    public string TemplateText => location.TemplateVersion is { } version
        ? "Version {0}".TranslateFormat(version)
        : "Not handed out".Translate();

    public string TemplateDetail => location.TemplateHandedOut is { } day ? "Handed out {0}".TranslateFormat(FranchiseText.Day(day)) : string.Empty;

    public bool IsCurrent => location.TemplateVersion == template.Version;
}

/// <summary>The Franchisees page: every location, who owns it, the terms of its agreement and the template it runs on.</summary>
public partial class FranchiseesPageViewModel : SortablePageViewModelBase
{
    private readonly FranchiseHubViewModel? _hub;
    private readonly List<FranchiseeRow> _all = [];

    public FranchiseesPageViewModel(FranchiseHubViewModel? hub = null)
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

    public FranchiseesTableColumnWidths ColumnWidths => App.FranchiseesColumnWidths;

    [ObservableProperty] private string _locationsText = string.Empty;
    [ObservableProperty] private string _locationsDetail = string.Empty;
    [ObservableProperty] private string _templateText = string.Empty;
    [ObservableProperty] private string _templateDetail = string.Empty;
    [ObservableProperty] private string _throughArgoText = string.Empty;
    [ObservableProperty] private string _throughArgoDetail = string.Empty;
    [ObservableProperty] private string _renewText = string.Empty;
    [ObservableProperty] private string _renewDetail = string.Empty;

    [ObservableProperty]
    private string? _searchQuery;

    partial void OnSearchQueryChanged(string? value) => DebounceSearch(() =>
    {
        CurrentPage = 1;
        Filter();
    });

    public BatchObservableCollection<FranchiseeRow> Rows { get; } = [];

    protected override void OnSortOrPageChanged() => Filter();

    public void Load()
    {
        _all.Clear();
        var books = FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData);
        if (books == null)
        {
            Rows.Clear();
            return;
        }
        var today = FranchiseHubViewModel.Today;
        _all.AddRange(books.Locations.OrderBy(l => l.Number).Select(l => new FranchiseeRow(l, books.Template, today)));

        LocationsText = books.Locations.Count.ToString();
        LocationsDetail = string.Join(", ", books.Locations.GroupBy(l => l.Province).OrderByDescending(g => g.Count())
            .Select(g => "{0} in {1}".TranslateFormat(g.Count(), FranchiseText.ProvinceName(g.Key))));
        var current = books.Locations.Count(l => l.TemplateVersion == books.Template.Version);
        TemplateText = "Version {0}".TranslateFormat(books.Template.Version);
        TemplateDetail = current == books.Locations.Count
            ? "Handed out to all {0} locations".TranslateFormat(current)
            : "Handed out to {0} of {1} locations".TranslateFormat(current, books.Locations.Count);
        var month = FranchisePack.LastMonth(today);
        var byArgo = books.Reports.Where(r => r.Report.Month == month && r.Delivery == ReportDelivery.ThroughArgo).Select(r => r.Report.Location).Distinct().Count();
        ThroughArgoText = byArgo.ToString();
        ThroughArgoDetail = "{0} of {1} for {2}".TranslateFormat(byArgo, books.Reports.Where(r => r.Report.Month == month).Select(r => r.Report.Location).Distinct().Count(), FranchiseText.Month(month));
        var renewing = books.Locations.Where(l => l.Agreement.TermEnds <= today.AddMonths(12)).OrderBy(l => l.Agreement.TermEnds).ToList();
        RenewText = renewing.Count.ToString();
        RenewDetail = renewing.Count == 0
            ? "None in the next 12 months".Translate()
            : "{0}, {1}".TranslateFormat(renewing[0].Title, renewing[0].Agreement.TermEnds.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture));
        Filter();
    }

    private void Filter()
    {
        var list = _all;
        if (!string.IsNullOrWhiteSpace(SearchQuery))
            list = list.RankBySearch(SearchQuery, r => [r.Title, r.Place, r.LegalName, r.Owner]).ToList();
        Rows.ReplaceAll(Paginate(list, "location", "locations"));
    }

    [RelayCommand]
    private void EditLocation(FranchiseeRow? row)
    {
        if (row != null)
            _hub?.Location.Open(row.Location);
    }

    [RelayCommand]
    private void HandOut(FranchiseeRow? row)
    {
        if (row != null)
            _hub?.HandOut.Open(row.Location);
    }

    [RelayCommand]
    private void OpenTemplate() => _hub?.Template.Open(CompanyTemplateModalViewModel.AccountsTab);

    [RelayCommand]
    private void OpenBrandFund() => _hub?.BrandFund.Open();

    [RelayCommand]
    private void AddLocation() => _hub?.Location.Open(null);
}
