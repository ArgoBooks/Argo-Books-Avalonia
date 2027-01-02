using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>A location, balance or account that can be left out of the sync.</summary>
public partial class FeedToggleRow : ObservableObject
{
    /// <summary>The provider's id for the location.</summary>
    public string Id { get; init; } = string.Empty;

    public required string Name { get; init; }

    public string Detail { get; init; } = string.Empty;

    [ObservableProperty]
    private bool _isIncluded;
}

/// <summary>One Square tax and the company's tax code its amounts are recorded under.</summary>
public partial class SquareTaxRow : ObservableObject
{
    public string SquareTaxId { get; init; } = string.Empty;

    public required string SquareLabel { get; init; }

    public required IReadOnlyList<FeedCategoryOption> Options { get; init; }

    [ObservableProperty]
    private FeedCategoryOption? _selected;
}

/// <summary>The Square tab in Settings: connecting the seller's Square account, what each sync brings in and where it lands.</summary>
public partial class SquareFeedViewModel : FeedConnectionViewModel
{
    public override string ProviderName => "Square";

    public override string Summary => "Bring your Square sales, tips, discounts, refunds, card fees and payouts into your books.".Translate();

    public override IReadOnlyList<string> ConnectSteps =>
    [
        "1. Click Connect Square. Square's sign-in page opens in your browser.".Translate(),
        "2. Sign in with the Square account your business uses and choose Allow.".Translate(),
        "3. Come back to Argo Books. The connection finishes by itself.".Translate()
    ];

    public override string AccessText =>
        "Argo Books can read your business name and locations, your orders and payments with their taxes, tips, discounts and card fees, your refunds, and your payouts. It cannot take payments, change your items or move money.".Translate();

    public override string ScheduleText =>
        "Argo Books asks Square for new sales every hour while it is open. When there is something new, a banner on the Revenue page offers to bring it in.".Translate();

    public ObservableCollection<FeedToggleRow> Locations { get; } = [];

    [ObservableProperty]
    private DateTimeOffset? _importFrom;

    public ObservableCollection<FeedCategoryOption> RevenueCategories { get; } = [];

    public ObservableCollection<FeedCategoryOption> ExpenseCategories { get; } = [];

    [ObservableProperty]
    private FeedCategoryOption? _salesCategory;

    [ObservableProperty]
    private FeedCategoryOption? _tipsCategory;

    [ObservableProperty]
    private FeedCategoryOption? _feesCategory;

    public ObservableCollection<SquareTaxRow> TaxRows { get; } = [];

    public override void Refresh(CompanyData data, DateTime now)
    {
        var square = data.Settings.Integrations.Square;
        State = square.EndedReason != null ? FeedConnectionState.NeedsAttention
            : square.Connected ? FeedConnectionState.Connected
            : FeedConnectionState.NotConnected;

        var included = square.Locations.Count(l => l.Included);
        AccountName = square.MerchantName ?? string.Empty;
        AccountDetail = square.Locations.Count == 1
            ? "1 location".Translate()
            : "{0} of {1} locations brought in".TranslateFormat(included, square.Locations.Count);
        LastSyncText = LastSynced(square.LastSyncTime);

        Fill(Locations, square.Locations.Select(l => new FeedToggleRow
        {
            Id = l.Id,
            Name = l.Name,
            Detail = l.Included ? string.Empty : "Left out".Translate(),
            IsIncluded = l.Included
        }));
        ImportFrom = square.ImportFrom is { } from ? new DateTimeOffset(from) : null;

        Fill(RevenueCategories, CategoriesOf(data, CategoryType.Revenue));
        Fill(ExpenseCategories, CategoriesOf(data, CategoryType.Expense));
        SalesCategory = RevenueCategories.FirstOrDefault(c => c.Id == square.SalesCategoryId);
        TipsCategory = RevenueCategories.FirstOrDefault(c => c.Id == square.TipsCategoryId);
        FeesCategory = ExpenseCategories.FirstOrDefault(c => c.Id == square.FeesCategoryId);

        var codes = new TaxCodeCatalog(data).ForSales(now)
            .Select(c => new FeedCategoryOption(c.Id, c.Name)).ToList();
        Fill(TaxRows, square.TaxCodes.Select(t => new SquareTaxRow
        {
            SquareTaxId = t.SquareTaxId,
            SquareLabel = "{0} ({1}%)".TranslateFormat(t.SquareName, t.Percentage.ToString("0.##")),
            Options = codes,
            Selected = codes.FirstOrDefault(c => c.Id == t.TaxCodeId)
        }));

        FillHistory(square.SyncHistory, h => "{0}, {1}".TranslateFormat(Plural(h.Days, "1 day of sales", "{0} days of sales"), Plural(h.Payouts, "1 payout", "{0} payouts")));

        var waiting = square.ImportedPayouts.Count(p => p.ArrivalDate.Date > BankCoverage(data));
        var matched = square.ImportedPayouts.Count - waiting;
        SyncFootnote = square.ImportedPayouts.Count == 0
            ? null
            : waiting == 0
                ? Plural(matched, "1 payout is matched to a deposit in your bank statements.", "All {0} payouts are matched to deposits in your bank statements.")
                : "{0} {1}".TranslateFormat(
                    Plural(matched, "1 payout is matched to a deposit in your bank statements.", "{0} payouts are matched to deposits in your bank statements."),
                    Plural(waiting, "1 is waiting for your next statement.", "{0} are waiting for your next statement."));

        if (NeedsAttention)
        {
            AttentionTitle = "Square stopped sharing your sales".Translate();
            AttentionText = square.EndedReason == "revoked"
                ? "Argo Books was removed from {0} in the Square Dashboard on {1}, so new sales are not coming in. Everything already brought in stays in your books.".TranslateFormat(
                    square.MerchantName ?? "Square", DateFormatService.Format(square.EndedAt ?? now))
                : "Your Square connection ended on {0}. Everything already brought in stays in your books.".TranslateFormat(DateFormatService.Format(square.EndedAt ?? now));
            AttentionAction = "Connect again".Translate();
        }
    }

    protected override string ProviderKey => FeedProviders.Square;

    protected override string GuideUrl => WebsiteUrls.SquareGuide;

    protected override string? ConnectionTokenOf(CompanyData data) => data.Settings.Integrations.Square.ConnectionToken;

    protected override void StoreConnection(CompanyData data, string connectionToken, DateTime now)
    {
        var square = data.Settings.Integrations.Square;
        square.Connected = true;
        square.ConnectionToken = connectionToken;
        square.EndedReason = null;
        square.EndedAt = null;
        // Sales start on the day of connecting unless an earlier date is chosen, so sales already entered by hand are not brought in twice.
        square.ImportFrom ??= now.Date;
    }

    protected override Task AfterConnectAsync(CompanyData data, FeedApiClient api, DateTime now, CancellationToken ct) =>
        new SquareFeedSync(api).ReadMerchantAsync(data, ct);

    protected override async Task RunSyncAsync(CompanyData data, FeedApiClient api)
    {
        if (!FeedsRelease.Ready)
            return;
        await IntegrationImportFlow.RunSquareAsync(data, api, new IntegrationImportFlow.Host
        {
            SetStatus = v => SyncStatus = v,
            Inform = App.ShowInfoDialogAsync
        });
    }

    protected override void ClearConnection(CompanyData data)
    {
        var square = data.Settings.Integrations.Square;
        square.Connected = false;
        square.ConnectionToken = null;
        square.EndedReason = null;
        square.EndedAt = null;
    }

    public override bool HasChanges(CompanyData data)
    {
        var square = data.Settings.Integrations.Square;
        return Locations.Any(row => square.Locations.FirstOrDefault(l => l.Id == row.Id) is { } l && l.Included != row.IsIncluded)
               || ImportFrom?.Date != square.ImportFrom?.Date
               || (SalesCategory?.Id != square.SalesCategoryId && SalesCategory != null)
               || (TipsCategory?.Id != square.TipsCategoryId && TipsCategory != null)
               || (FeesCategory?.Id != square.FeesCategoryId && FeesCategory != null)
               || TaxRows.Any(row => square.TaxCodes.FirstOrDefault(t => t.SquareTaxId == row.SquareTaxId) is { } t
                                     && row.Selected != null && t.TaxCodeId != row.Selected.Id);
    }

    public override void Apply(CompanyData data)
    {
        var square = data.Settings.Integrations.Square;
        foreach (var row in Locations)
            if (square.Locations.FirstOrDefault(l => l.Id == row.Id) is { } location)
                location.Included = row.IsIncluded;
        if (ImportFrom is { } from)
            square.ImportFrom = from.Date;
        if (SalesCategory != null) square.SalesCategoryId = SalesCategory.Id;
        if (TipsCategory != null) square.TipsCategoryId = TipsCategory.Id;
        if (FeesCategory != null) square.FeesCategoryId = FeesCategory.Id;
        foreach (var row in TaxRows)
            if (row.Selected != null && square.TaxCodes.FirstOrDefault(t => t.SquareTaxId == row.SquareTaxId) is { } tax)
                tax.TaxCodeId = row.Selected.Id;
    }

    /// <summary>The last day the company's imported bank statements cover.</summary>
    private static DateTime BankCoverage(CompanyData data) =>
        data.BankImportSessions.SelectMany(s => s.Lines).Select(l => l.Date.Date).DefaultIfEmpty(DateTime.MinValue).Max();
}
