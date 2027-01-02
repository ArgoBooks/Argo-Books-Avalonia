using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The banks whose accounts come into Bank Matching through their own sign-in page.</summary>
public enum BankFeedProvider
{
    Wise,
    Qonto
}

/// <summary>One account at the bank, the name Bank Matching gives it, and whether it comes in.</summary>
public partial class BankFeedAccountRow : ObservableObject
{
    /// <summary>The bank's id for the account.</summary>
    public string Id { get; init; } = string.Empty;

    public required string BankName { get; init; }

    /// <summary>"EUR · FR76 •••• 4821".</summary>
    public required string Detail { get; init; }

    public required string BalanceText { get; init; }

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _isIncluded;
}

/// <summary>The Wise and Qonto tabs in Settings: connecting the business's account, which accounts come into Bank Matching and how.</summary>
public partial class BankFeedViewModel(BankFeedProvider provider) : FeedConnectionViewModel
{
    public BankFeedProvider Provider { get; } = provider;

    public bool IsWise => Provider == BankFeedProvider.Wise;

    public bool IsQonto => Provider == BankFeedProvider.Qonto;

    public override string ProviderName => IsWise ? "Wise" : "Qonto";

    public override string Summary => IsWise
        ? "Bring each Wise Business balance into Bank Matching as its own account, and match every line to your books.".Translate()
        : "Bring your Qonto accounts into Bank Matching, with the receipts your team added in Qonto.".Translate();

    public override IReadOnlyList<string> ConnectSteps => IsWise
        ?
        [
            "1. Click Connect Wise. Wise's sign-in page opens in your browser.".Translate(),
            "2. Sign in, choose your business profile and allow Argo Books to read it.".Translate(),
            "3. Confirm it's you with the Wise app or a code Wise sends you.".Translate(),
            "4. Come back to Argo Books. The connection finishes by itself.".Translate()
        ]
        :
        [
            "1. Click Connect Qonto. Qonto's sign-in page opens in your browser.".Translate(),
            "2. Sign in, choose your company and allow Argo Books to read it.".Translate(),
            "3. Come back to Argo Books. The connection finishes by itself.".Translate()
        ];

    public override string AccessText => IsWise
        ? "Argo Books can read your business profile, your balances and their statements. It cannot send money, convert currencies or change anything in Wise.".Translate()
        : "Argo Books can read your company, your accounts, their transactions and the receipts attached to them. It cannot make transfers, pay cards or change anything in Qonto.".Translate();

    public override string ScheduleText => IsWise
        ? "Argo Books asks Wise for new transactions each morning and when you open Bank Matching. New lines are matched to your records as they arrive.".Translate()
        : "Argo Books asks Qonto for new transactions every hour while it is open and when you open Bank Matching. New lines are matched to your records as they arrive.".Translate();

    public string AccountsHeading => IsWise ? "Balances".Translate() : "Accounts".Translate();

    public string AccountsText => IsWise
        ? "Each balance is its own account in Bank Matching, in its own currency.".Translate()
        : "Each account is its own account in Bank Matching.".Translate();

    public string FeesLabel => IsWise ? "Wise fees".Translate() : "Qonto fees".Translate();

    public string FeesText => IsWise
        ? "Fee lines are offered as an expense in this category, with Wise as the supplier.".Translate()
        : "Subscription and card fee lines are offered as an expense in this category, with Qonto as the supplier.".Translate();

    public ObservableCollection<BankFeedAccountRow> Accounts { get; } = [];

    [ObservableProperty]
    private DateTimeOffset? _importFrom;

    public ObservableCollection<FeedCategoryOption> ExpenseCategories { get; } = [];

    [ObservableProperty]
    private FeedCategoryOption? _feesCategory;

    [ObservableProperty]
    private bool _conversionsAsTransfers;

    [ObservableProperty]
    private bool _attachReceipts;

    [ObservableProperty]
    private bool _useBankVat;

    [ObservableProperty]
    private bool _includePending;

    /// <summary>Wise: when the next 90-day approval is due.</summary>
    [ObservableProperty]
    private string? _approvalText;

    public string FileImportHeading => CanSignIn ? "Or import a statement file".Translate() : "Import a statement file".Translate();

    public string FileImportText =>
        "In Wise, open Statements and reports, choose Statements, pick the currencies and download them as CAMT.053 or CSV. Each currency in the file goes to its own balance in Bank Matching.".Translate();

    public override void Refresh(CompanyData data, DateTime now)
    {
        var feed = IsWise ? data.Settings.Integrations.Wise : data.Settings.Integrations.Qonto;
        State = feed.EndedReason != null ? FeedConnectionState.NeedsAttention
            : feed.Connected ? FeedConnectionState.Connected
            : FeedConnectionState.NotConnected;

        AccountName = feed.HolderName ?? string.Empty;
        var included = feed.Accounts.Count(a => a.Included);
        AccountDetail = IsWise
            ? Plural(included, "1 balance brought in", "{0} balances brought in")
            : Plural(included, "1 account brought in", "{0} accounts brought in");
        LastSyncText = LastSynced(feed.LastSyncTime);

        Fill(Accounts, feed.Accounts.Select(a => new BankFeedAccountRow
        {
            Id = a.Id,
            BankName = a.BankName,
            Detail = a.MaskedNumber is { Length: > 0 } number ? "{0} · {1}".TranslateFormat(a.Currency, number) : CurrencyName(a.Currency),
            BalanceText = CurrencyInfo.GetByCode(a.Currency).Format(a.Balance),
            Name = a.Name,
            IsIncluded = a.Included
        }));
        ImportFrom = feed.ImportFrom is { } from ? new DateTimeOffset(from) : null;

        Fill(ExpenseCategories, CategoriesOf(data, CategoryType.Expense));
        FeesCategory = ExpenseCategories.FirstOrDefault(c => c.Id == feed.FeesCategoryId);
        ConversionsAsTransfers = feed.ConversionsAsTransfers;
        AttachReceipts = feed.AttachReceipts;
        UseBankVat = feed.UseBankVat;
        IncludePending = feed.IncludePending;

        ApprovalText = IsWise && feed.ApprovedOn is { } approved && State == FeedConnectionState.Connected
            ? "Wise asks you to confirm it's you every 90 days before it shares your statements. The next time is due by {0}.".TranslateFormat(
                DateFormatService.Format(approved.AddDays(90)))
            : null;

        FillHistory(feed.SyncHistory, h => IsQonto && h.Receipts > 0
                ? "{0}, {1}, {2}".TranslateFormat(Plural(h.Lines, "1 new line", "{0} new lines"), Plural(h.Matched, "1 matched", "{0} matched"),
                    Plural(h.Receipts, "1 receipt", "{0} receipts"))
                : "{0}, {1}".TranslateFormat(Plural(h.Lines, "1 new line", "{0} new lines"), Plural(h.Matched, "1 matched", "{0} matched")));
        SyncFootnote = null;

        if (NeedsAttention)
            DescribeAttention(feed, now);
    }

    private void DescribeAttention(BankFeedSettings feed, DateTime now)
    {
        var lastSync = feed.LastSyncTime is { } t ? DateFormatService.Format(t) : DateFormatService.Format(now);
        switch (feed.EndedReason)
        {
            case "approval":
                AttentionTitle = "Wise needs you to confirm it's you".Translate();
                AttentionText = "Wise asks for this every 90 days before it shares your statements. Your last approval was on {0}. Nothing is missed: the next sync brings in everything since {1}.".TranslateFormat(
                    DateFormatService.Format(feed.ApprovedOn ?? now), lastSync);
                AttentionAction = "Approve in Wise".Translate();
                break;
            case "expired":
                AttentionTitle = "Your {0} connection has ended".TranslateFormat(ProviderName);
                AttentionText = "{0} ends a connection that goes 90 days without a sync. The last sync was on {1}. Connect again to bring in everything since then.".TranslateFormat(
                    ProviderName, lastSync);
                AttentionAction = "Connect again".Translate();
                break;
            default:
                AttentionTitle = "{0} stopped sharing your accounts".TranslateFormat(ProviderName);
                AttentionText = "Argo Books was removed from {0} in {1} on {2}, so new transactions are not coming in. Everything already in Bank Matching stays there.".TranslateFormat(
                    feed.HolderName ?? ProviderName, ProviderName, DateFormatService.Format(feed.EndedAt ?? now));
                AttentionAction = "Connect again".Translate();
                break;
        }
    }

    public override bool CanSignIn => !IsWise || FeedsRelease.WiseSignInReady;

    protected override string ProviderKey => IsWise ? FeedProviders.Wise : FeedProviders.Qonto;

    protected override string GuideUrl => IsWise ? WebsiteUrls.WiseGuide : WebsiteUrls.QontoGuide;

    private BankFeedSettings FeedOf(CompanyData data) => IsWise ? data.Settings.Integrations.Wise : data.Settings.Integrations.Qonto;

    protected override string? ConnectionTokenOf(CompanyData data) => FeedOf(data).ConnectionToken;

    protected override void StoreConnection(CompanyData data, string connectionToken, DateTime now)
    {
        var feed = FeedOf(data);
        feed.Connected = true;
        feed.ConnectionToken = connectionToken;
        feed.EndedReason = null;
        feed.EndedAt = null;
        feed.ImportFrom ??= now.Date;
        if (IsWise)
            feed.ApprovedOn = now.Date;
    }

    protected override void ClearConnection(CompanyData data)
    {
        var feed = FeedOf(data);
        feed.Connected = false;
        feed.ConnectionToken = null;
        feed.EndedReason = null;
        feed.EndedAt = null;
    }

    protected override async Task AfterConnectAsync(CompanyData data, FeedApiClient api, DateTime now, CancellationToken ct)
    {
        if (IsQonto)
            await new QontoFeedSync(api).ReadOrganizationAsync(data, ct);
    }

    protected override Task RunSyncAsync(CompanyData data, FeedApiClient api) =>
        IsQonto ? QontoFeedSchedule.RunAsync(data, api) : Task.CompletedTask;

    public override bool HasChanges(CompanyData data)
    {
        var feed = FeedOf(data);
        return Accounts.Any(row => feed.Accounts.FirstOrDefault(a => a.Id == row.Id) is { } a
                                   && (a.Included != row.IsIncluded || (a.Name != row.Name.Trim() && row.Name.Trim().Length > 0)))
               || ImportFrom?.Date != feed.ImportFrom?.Date
               || (FeesCategory != null && FeesCategory.Id != feed.FeesCategoryId)
               || ConversionsAsTransfers != feed.ConversionsAsTransfers
               || AttachReceipts != feed.AttachReceipts
               || UseBankVat != feed.UseBankVat
               || IncludePending != feed.IncludePending;
    }

    public override void Apply(CompanyData data)
    {
        var feed = FeedOf(data);
        foreach (var row in Accounts)
        {
            if (feed.Accounts.FirstOrDefault(a => a.Id == row.Id) is not { } account)
                continue;
            account.Included = row.IsIncluded;
            if (row.Name.Trim().Length > 0)
                account.Name = row.Name.Trim();
        }
        if (ImportFrom is { } from)
            feed.ImportFrom = from.Date;
        if (FeesCategory != null)
            feed.FeesCategoryId = FeesCategory.Id;
        feed.ConversionsAsTransfers = ConversionsAsTransfers;
        feed.AttachReceipts = AttachReceipts;
        feed.UseBankVat = UseBankVat;
        feed.IncludePending = IncludePending;
    }

    private static string CurrencyName(string code) => CurrencyInfo.GetByCode(code).Name.Translate();

    [RelayCommand]
    private async Task ImportStatement()
    {
        if (!IsWise || IsReadOnly || !FeedsRelease.Ready)
            return;
        await App.ImportWiseStatementAsync();
        if (App.CompanyManager?.CompanyData is { } data)
            Refresh(data, Clock());
    }
}
