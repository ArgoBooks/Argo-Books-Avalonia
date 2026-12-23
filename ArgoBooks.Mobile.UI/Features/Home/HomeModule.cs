using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>Registers Home, its two sheets and global search, and the screens the renderer draws of them.</summary>
internal static class HomeModule
{
    public const string SearchRoute = "search";
    public const string PeriodRoute = "home/period";
    public const string CompaniesRoute = "home/companies";

    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.Home, _ => new HomePage { DataContext = new HomeViewModel() });
        Routes.Register(SearchRoute, r => new SearchPage { DataContext = new SearchViewModel(r.Get("q")) }, RouteKind.FullScreen);
        Routes.Register(PeriodRoute, r => new PeriodSheet(r.GetParameter<string>() ?? r.Get("selected")), RouteKind.Sheet);
        Routes.Register(CompaniesRoute, _ => new CompanySheet(), RouteKind.Sheet);

        ScreenCatalog.Register("home", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell();
        }, "Home with the sample books, this month");

        ScreenCatalog.Register("home-loss", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home + "?period=" + SnapPeriodKeys.LastMonth);
        }, "Home on last month, a loss");

        ScreenCatalog.Register("home-first-sync", ctx =>
        {
            ctx.Books.SetSnapshot(null);
            ctx.Books.SetStatus(new SyncStatus { Online = true, WaitingForFirstSync = true, AsOf = ctx.Now.UtcDateTime });
            return ctx.Shell();
        }, "Home right after pairing, before the first books arrive");

        ScreenCatalog.Register("home-offline", ctx =>
        {
            ctx.Books.WithSamplePending();
            ctx.Books.SetPending(ctx.Books.Pending.Where(p => p.State == PendingState.Ready && p.Kind == PhoneOpKinds.ExpenseAdd).ToList());
            ctx.Books.SetStatus(Offline(Fresh(ctx, minutesAgo: 25)));
            return ctx.Shell();
        }, "Home offline with a receipt waiting to send");

        ScreenCatalog.Register("home-stale", ctx =>
        {
            var updated = ctx.Now.UtcDateTime.AddDays(-3).AddHours(-2);
            ctx.Books.SetStatus(new SyncStatus
            {
                Online = true, Stale = true, BooksUpdatedAt = updated, ComputerLastSeenAt = updated, LastRefreshAt = ctx.Now.UtcDateTime,
                SnapshotGeneratedAt = updated, AsOf = ctx.Now.UtcDateTime
            });
            return ctx.Shell();
        }, "Home when the computer hasn't sent books for three days");

        ScreenCatalog.Register("home-needs-a-look", ctx =>
        {
            var books = ctx.CopySnapshot();
            if (books.Figures.SalesTax.FirstOrDefault(r => !r.Filed && r.Owed > 0) is { } tax)
            {
                tax.DueDate = books.Today.AddDays(12);
                tax.Status = SnapSalesTaxStatus.Due;
            }
            ctx.Books.SetSnapshot(books);
            ctx.Books.WithSamplePending();
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, _ => ScrollHome(page => page.OutboxTop));
        }, "Home with waiting items, drafts, items that need a look, overdue invoices and sales tax due");

        ScreenCatalog.Register("home-hidden-amounts", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            DisplaySettings.Current.HideAmounts = true;
            return ctx.Shell();
        }, "Home with amounts hidden");

        ScreenCatalog.Register("home-lower", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, _ => ScrollHome(page => page.CashFlowTop));
        }, "Home scrolled to cash flow and top spending");

        ScreenCatalog.Register("home-bottom", ctx =>
        {
            ctx.Books.WithSamplePending();
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, _ => ScrollHome(_ => double.MaxValue));
        }, "Home scrolled to the end: recent activity with waiting items, and quick actions");

        ScreenCatalog.Register("home-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            foreach (var period in books.Figures.Periods)
            {
                period.Revenue = period.Expenses = period.NetProfit = 0;
                period.Margin = null;
                period.Previous = null;
                period.Change = new SnapPeriodChange();
            }
            books.Figures.CashFlow.Clear();
            books.Figures.Receivables = new SnapReceivables();
            books.Figures.TopExpenseCategories.Clear();
            books.Figures.SalesTax.Clear();
            books.Lists.Transactions.Clear();
            books.Lists.Invoices.Clear();
            ctx.Books.SetSnapshot(books);
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell();
        }, "Home for a new company with nothing in it yet");

        ScreenCatalog.Register("sheet-period", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, nav => nav.Open(PeriodRoute + "?selected=" + SnapPeriodKeys.ThisMonth));
        }, "The period sheet over Home");

        ScreenCatalog.Register("sheet-company-switcher", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            ctx.Books.WithSamplePending();
            var maple = new FakeBooks(SampleSnapshot.Minimal());
            var older = ctx.Now.UtcDateTime.AddDays(-3);
            maple.SetStatus(new SyncStatus { Online = true, Stale = true, BooksUpdatedAt = older, ComputerLastSeenAt = older, AsOf = ctx.Now.UtcDateTime });
            ctx.Hub.Add(maple);
            ctx.Hub.Add(new FakeBooks(null, "riverside-repairs", "Riverside Repairs"));
            var old = new FakeBooks(null, "harbour-cafe", "Harbour Cafe");
            old.SetStatus(new SyncStatus { Revoked = true, AsOf = ctx.Now.UtcDateTime });
            ctx.Hub.Add(old);
            return ctx.Shell(Routes.Home, nav => nav.Open(CompaniesRoute));
        }, "The company switcher with fresh, stale, waiting and disconnected companies");

        ScreenCatalog.Register("search", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            ctx.Preferences.SetString(SearchViewModel.RecentPreference, string.Join('\n', "Robert Kim", "INV-2025-013", "84.20", "Staples"));
            return ctx.Shell(Routes.Home, nav => nav.Open(SearchRoute));
        }, "Search before typing, with recent searches");

        ScreenCatalog.Register("search-results", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            ctx.Books.WithSamplePending();
            return ctx.Shell(Routes.Home, nav => nav.Open(SearchRoute + "?q=kim"));
        }, "Search results grouped by kind");

        ScreenCatalog.Register("search-amount", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, nav => nav.Open(SearchRoute + "?q=803"));
        }, "Search by an amount");

        ScreenCatalog.Register("search-nothing", ctx =>
        {
            ctx.Books.SetStatus(Fresh(ctx));
            return ctx.Shell(Routes.Home, nav => nav.Open(SearchRoute + "?q=zebra"));
        }, "Search that finds nothing");
    }

    private static SyncStatus Fresh(ScreenContext ctx, int minutesAgo = 4)
    {
        var now = ctx.Now.UtcDateTime;
        var updated = now.AddMinutes(-minutesAgo);
        return new SyncStatus
        {
            Online = true, LastRefreshAt = now, LastAttemptAt = now, SnapshotGeneratedAt = updated, BooksUpdatedAt = updated,
            ComputerLastSeenAt = updated, ServerQueueCount = 0, AsOf = now
        };
    }

    private static SyncStatus Offline(SyncStatus s) => new()
    {
        Online = false, LastRefreshAt = s.LastRefreshAt, LastAttemptAt = s.LastAttemptAt, SnapshotGeneratedAt = s.SnapshotGeneratedAt,
        BooksUpdatedAt = s.BooksUpdatedAt, ComputerLastSeenAt = s.ComputerLastSeenAt, AsOf = s.AsOf
    };

    // Renders of the lower part of Home scroll the page once layout has run, the way a thumb would.
    private static void ScrollHome(Func<HomePage, double> offset)
    {
        if (MobileApp.Navigator.CurrentPage is HomePage page)
            page.ScrollOnceLaidOut(() => offset(page));
    }
}
