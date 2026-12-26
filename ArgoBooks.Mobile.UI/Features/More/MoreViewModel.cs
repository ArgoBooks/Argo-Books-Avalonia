using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.More;

public enum MoreSection { Customers, Suppliers, Products, Quotes, Mileage, Payroll, SalesTax, Reports }

/// <summary>One record section on the More tab, with the computer's figures in its subtitle.</summary>
public sealed record MoreRecordRow(MoreSection Section, string Title, string? Subtitle, string? Count, string Route)
{
    public bool ShowDivider { get; init; }

    public Geometry Icon => Section switch
    {
        MoreSection.Customers => Icons.Group,
        MoreSection.Suppliers => Icons.Store,
        MoreSection.Products => Icons.Inventory,
        MoreSection.Quotes => Icons.Quote,
        MoreSection.Mileage => Icons.Mileage,
        MoreSection.Payroll => Icons.Payroll,
        MoreSection.SalesTax => Icons.Tax,
        _ => Icons.Report
    };

    public int Tint => (int)Section % 6;
}

/// <summary>The More tab: the company and its plan, the record sections with counts, then sync, companies, settings and help.</summary>
public sealed partial class MoreViewModel : BooksViewModel
{
    private readonly IClock? _clock;
    private readonly DisplaySettings _display;

    public MoreViewModel(IBooksHub? hub = null, IClock? clock = null, DisplaySettings? display = null, IAppInfo? appInfo = null) : base(hub)
    {
        _clock = clock;
        _display = display ?? DisplaySettings.Current;
        VersionText = "Argo Books " + (appInfo ?? MobileApp.AppInfo).VersionName;
        _display.Changed += OnDisplayChanged;
        Build();
    }

    public string VersionText { get; }

    [ObservableProperty]
    public partial IReadOnlyList<MoreRecordRow> Records { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasBooks { get; private set; }

    /// <summary>With no company on the phone, the sample books are offered under pairing.</summary>
    [ObservableProperty]
    public partial bool ShowExplore { get; private set; }

    public string ExploreText => SampleBooksText.Explore;

    [ObservableProperty]
    public partial string PlanText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial PillKind PlanKind { get; private set; }

    /// <summary>"Updated 4 min ago", "Offline, showing your books from 9:37" or "Your books are on their way".</summary>
    [ObservableProperty]
    public partial string FreshnessText { get; private set; } = string.Empty;

    /// <summary>The notice that stops the books updating (disconnected, pair again, update the app), or null.</summary>
    [ObservableProperty]
    public partial SyncNotice? Notice { get; private set; }

    [ObservableProperty]
    public partial string ActivitySubtitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? ActivityPillText { get; private set; }

    [ObservableProperty]
    public partial PillKind ActivityPillKind { get; private set; }

    public override void OnClosed()
    {
        _display.Changed -= OnDisplayChanged;
        base.OnClosed();
    }

    protected override void OnBooksChanged() => Build();

    [RelayCommand]
    private void Open(string route) => MobileApp.Navigator.Open(route);

    [RelayCommand]
    private void OpenRecord(MoreRecordRow row) => MobileApp.Navigator.Open(row.Route);

    [RelayCommand]
    private void Pair() => MobileApp.Navigator.Open(MoreRoutes.Pair);

    [RelayCommand]
    private Task ExploreAsync() => SampleBooksActions.ExploreAsync();

    [RelayCommand]
    private async Task OpenHelpAsync() => await MobileApp.Launcher.OpenUrlAsync(MoreRoutes.HelpUrl);

    [RelayCommand]
    private async Task NoticeActionAsync()
    {
        switch (Notice?.Kind)
        {
            case SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing:
                MobileApp.Navigator.Open(MoreRoutes.Pair);
                break;
            case SyncNoticeKind.AppNeedsUpdate:
                await MobileApp.Launcher.OpenUrlAsync(MoreRoutes.StoreUrl);
                break;
        }
    }

    private void Build()
    {
        // The sample books run on their own day, so the clock is looked up each time rather than kept.
        var now = (_clock ?? MobileApp.Clock).Now;
        HasBooks = Books is not null;
        ShowExplore = Books is null && Hub is SampleBooksHub { CanExploreSample: true };
        var notice = SyncNotices.For(Status, now.UtcDateTime);
        Notice = notice?.Kind is SyncNoticeKind.Revoked or SyncNoticeKind.NeedsPairing or SyncNoticeKind.AppNeedsUpdate ? notice : null;
        FreshnessText = Freshness(Status, now);

        var plan = Snapshot?.Company.Plan;
        PlanText = plan is null ? string.Empty : plan == SnapPlans.Free ? "Free".Translate() : "Premium".Translate();
        PlanKind = plan == SnapPlans.Free ? PillKind.Neutral : PillKind.Info;

        Records = Snapshot is { } books ? RecordRows(books, DateOnly.FromDateTime(now.LocalDateTime)) : DefaultRows();

        var pending = Pending;
        var needALook = pending.Count(p => p.NeedsAttention);
        var drafts = pending.Count(p => p.State == PendingState.Draft);
        var waiting = pending.Count(p => p.State is PendingState.Ready or PendingState.Sending or PendingState.Sent);
        (ActivityPillText, ActivityPillKind) = needALook > 0 ? ("{0} need a look".TranslateFormat(needALook), PillKind.Warning)
            : drafts > 0 ? ("{0} to review".TranslateFormat(drafts), PillKind.Neutral)
            : waiting > 0 ? ("{0} waiting".TranslateFormat(waiting), PillKind.Info)
            : ((string?)null, PillKind.Neutral);
        ActivitySubtitle = Books is null ? "Nothing on this phone yet".Translate() : FreshnessText;
    }

    /// <summary>How fresh the books are in a few words, for the company card and the sync row.</summary>
    public static string Freshness(SyncStatus status, DateTimeOffset now)
    {
        if (status.Revoked || status.NeedsPairing)
            return "Not connected to your computer".Translate();
        if (status.WaitingForFirstSync || status.BooksUpdatedAt is null)
            return "Your books are on their way".Translate();
        var updated = new DateTimeOffset(DateTime.SpecifyKind(status.BooksUpdatedAt.Value, DateTimeKind.Utc));
        if (!status.Online)
            return "Offline, books from {0}".TranslateFormat(DateOnly.FromDateTime(updated.LocalDateTime) == DateOnly.FromDateTime(now.LocalDateTime)
                ? DateText.Time(updated)
                : DateText.Day(DateOnly.FromDateTime(updated.LocalDateTime), DateOnly.FromDateTime(now.LocalDateTime)));
        return RelativeTime.Updated(updated, now);
    }

    /// <summary>The record sections, each with a count and a subtitle from the computer's own figures.</summary>
    public static IReadOnlyList<MoreRecordRow> RecordRows(PhoneSnapshot books, DateOnly today)
    {
        var lists = books.Lists;
        var figures = books.Figures;
        var company = books.Company;
        var rows = new List<MoreRecordRow>
        {
            new(MoreSection.Customers, "Customers".Translate(), Owed(figures.Receivables.Outstanding, figures.Receivables.Pending, "Owed to you: rate pending".Translate(), "{0} owed to you".Translate(), "Nobody owes you right now".Translate()),
                Count(lists.Customers.Count), MoreRoutes.Customers),
            new(MoreSection.Suppliers, "Suppliers".Translate(), Owed(figures.Payables.Outstanding, figures.Payables.Pending, "To pay: rate pending".Translate(), "{0} to pay".Translate(), "Nothing to pay right now".Translate()),
                Count(lists.Suppliers.Count), MoreRoutes.Suppliers),
            new(MoreSection.Products, "Products and services".Translate(), ProductsSubtitle(books), Count(lists.Products.Count), MoreRoutes.Products),
            new(MoreSection.Quotes, "Quotes".Translate(), QuotesSubtitle(lists.Quotes), Count(lists.Quotes.Count), MoreRoutes.Quotes)
        };
        if (company.Features.Mileage || lists.Trips.Count > 0)
        {
            var last = lists.Trips.Count == 0 ? (DateOnly?)null : lists.Trips.Max(t => t.Date);
            rows.Add(new(MoreSection.Mileage, "Mileage".Translate(), last is { } day ? "Last trip {0}".TranslateFormat(DateText.Short(day, today)) : "Log trips for mileage".Translate(), null, MoreRoutes.Mileage));
        }
        if (company.Features.Payroll || lists.PayRuns.Count > 0)
        {
            var last = lists.PayRuns.Where(r => !string.Equals(r.Status, "Void", StringComparison.OrdinalIgnoreCase))
                .Select(r => (DateOnly?)r.PayDate).DefaultIfEmpty().Max();
            rows.Add(new(MoreSection.Payroll, "Payroll".Translate(), last is { } day ? "Last pay run {0}".TranslateFormat(DateText.Short(day, today)) : "No pay runs yet".Translate(), null, MoreRoutes.Payroll));
        }
        if (company.TaxRegistrations.Count > 0 || figures.SalesTax.Count > 0)
            rows.Add(new(MoreSection.SalesTax, "Sales tax".Translate(), SalesTaxSubtitle(figures.SalesTax, today), null, MoreRoutes.SalesTax));
        rows.Add(new(MoreSection.Reports, "Reports".Translate(), "Profit and loss and more".Translate(), null, MoreRoutes.Reports));
        return Divided(rows);
    }

    private static IReadOnlyList<MoreRecordRow> DefaultRows() => Divided(
    [
        new(MoreSection.Customers, "Customers".Translate(), null, null, MoreRoutes.Customers),
        new(MoreSection.Suppliers, "Suppliers".Translate(), null, null, MoreRoutes.Suppliers),
        new(MoreSection.Products, "Products and services".Translate(), null, null, MoreRoutes.Products),
        new(MoreSection.Quotes, "Quotes".Translate(), null, null, MoreRoutes.Quotes),
        new(MoreSection.Reports, "Reports".Translate(), null, null, MoreRoutes.Reports)
    ]);

    private static IReadOnlyList<MoreRecordRow> Divided(List<MoreRecordRow> rows) =>
        rows.Select((row, i) => row with { ShowDivider = i > 0 }).ToList();

    private static string? Count(int count) => count.ToString("N0");

    private static string Owed(decimal amount, bool pending, string pendingText, string amountText, string none)
    {
        if (pending)
            return pendingText;
        if (amount <= 0)
            return none;
        try
        {
            return string.Format(PhoneLanguage.Culture, amountText, Money.Display(amount));
        }
        catch (FormatException)
        {
            return Money.Display(amount);
        }
    }

    private static string ProductsSubtitle(PhoneSnapshot books)
    {
        var stock = books.Figures.Stock;
        if (books.Company.Features.Inventory && stock.OutOfStockCount > 0)
            return "{0} out of stock".TranslateFormat(stock.OutOfStockCount.ToString("N0", PhoneLanguage.Culture));
        if (books.Company.Features.Inventory && stock.LowStockCount > 0)
            return "{0} low on stock".TranslateFormat(stock.LowStockCount.ToString("N0", PhoneLanguage.Culture));
        return books.Company.Features.Inventory ? "Prices, costs and stock".Translate() : "Prices and costs".Translate();
    }

    private static string QuotesSubtitle(IReadOnlyList<SnapQuote> quotes)
    {
        var waiting = quotes.Count(q => string.Equals(q.Status, "Sent", StringComparison.OrdinalIgnoreCase) && !q.IsExpired);
        return waiting switch
        {
            0 => quotes.Count == 0 ? "None yet".Translate() : "None waiting for a reply".Translate(),
            1 => "1 waiting for a reply".Translate(),
            _ => "{0} waiting for a reply".TranslateFormat(waiting.ToString("N0", PhoneLanguage.Culture))
        };
    }

    private static string SalesTaxSubtitle(IReadOnlyList<SnapSalesTaxRow> rows, DateOnly today)
    {
        var overdue = rows.FirstOrDefault(r => r.Status == SnapSalesTaxStatus.Overdue);
        if (overdue is not null)
            return "{0} is overdue".TranslateFormat(overdue.PeriodLabel);
        var next = rows.Where(r => !r.Filed && r.DueDate is { } due && due >= today).OrderBy(r => r.DueDate).FirstOrDefault();
        if (next?.DueDate is { } due)
            return "{0} due {1}".TranslateFormat(next.PeriodLabel, DateText.Short(due, today));
        return rows.Count == 0 ? "No periods yet".Translate() : "Every period filed".Translate();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => UiThread.Post(Build);
}
