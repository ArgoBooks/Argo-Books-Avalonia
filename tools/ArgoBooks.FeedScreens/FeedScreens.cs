using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using Avalonia.Controls;
using static ArgoBooks.FeedScreens.SampleFeeds;

namespace ArgoBooks.FeedScreens;

/// <summary>The design's screens: connecting Square, Wise and Qonto, what comes in, the review, sync status and a lost connection.</summary>
internal static class FeedScreensList
{
    // Integrations is the last of the Settings window's tabs.
    private const int IntegrationsTab = 12;

    public static void Register(ScreenList list)
    {
        list.Add("01-square-connect", "Square tab before connecting", c =>
            SettingsAsync(c, Cafe(SquareStage.NotConnected), CafeNow, "Square", s => s.SquareFeed));
        list.Add("02-square-signing-in", "Square tab while Square's sign-in page is open", c =>
            SettingsAsync(c, Cafe(SquareStage.NotConnected), CafeNow, "Square", s => s.SquareFeed, connecting: true));
        list.Add("03-square-what-comes-in", "Square tab connected: locations, categories and the tax code", c =>
            SettingsAsync(c, Cafe(SquareStage.Synced), CafeNow, "Square", s => s.SquareFeed, scrollTo: "What comes in"));
        list.Add("04-square-new-sales-banner", "Revenue page with Square's new sales waiting", c => RevenueBannerAsync(c));
        list.Add("05-square-review", "Bring in from Square: the week's sales and payouts", c => SquareReviewAsync(c));
        list.Add("06-square-review-where-it-goes", "Bring in from Square: where each part goes", c => SquareReviewAsync(c, toEnd: true));
        list.Add("07-square-sync-status", "Square tab: sync status", c =>
            SettingsAsync(c, Cafe(SquareStage.Synced), CafeNow, "Square", s => s.SquareFeed, scrollTo: "Sync status"));
        list.Add("08-square-access-removed", "Square tab after the café removed Argo Books in Square", c =>
            SettingsAsync(c, Cafe(SquareStage.Removed), CafeRemovedNow, "Square", s => s.SquareFeed));

        list.Add("09-wise-connect", "Wise tab before connecting, with the statement file import", c =>
            SettingsAsync(c, Studio(WiseStage.NotConnected), StudioNow, "Wise", s => s.WiseFeed));
        list.Add("10-wise-signing-in", "Wise tab while Wise's sign-in page is open", c =>
            SettingsAsync(c, Studio(WiseStage.NotConnected), StudioNow, "Wise", s => s.WiseFeed, connecting: true));
        list.Add("11-wise-balances-and-what-comes-in", "Wise tab connected: the three balances and what comes in", c =>
            SettingsAsync(c, Studio(WiseStage.Connected), StudioNow, "Wise", s => s.WiseFeed, scrollTo: "Balances"));
        list.Add("12-wise-euro-balance-in-bank-matching", "Bank Matching on the Wise EUR balance", c =>
            BankMatchingAsync(c, Studio(WiseStage.Connected), "wise:EUR"));
        list.Add("13-wise-sync-status", "Wise tab: sync status", c =>
            SettingsAsync(c, Studio(WiseStage.Connected), StudioNow, "Wise", s => s.WiseFeed, scrollTo: "Sync status"));
        list.Add("14-wise-approve-every-90-days", "Wise tab when Wise wants its 90-day approval", c =>
            SettingsAsync(c, Studio(WiseStage.NeedsApproval), StudioApprovalNow, "Wise", s => s.WiseFeed));

        list.Add("15-qonto-connect", "Qonto tab before connecting", c =>
            SettingsAsync(c, Shop(QontoStage.NotConnected), ShopNow, "Qonto", s => s.QontoFeed));
        list.Add("16-qonto-signing-in", "Qonto tab while Qonto's sign-in page is open", c =>
            SettingsAsync(c, Shop(QontoStage.NotConnected), ShopNow, "Qonto", s => s.QontoFeed, connecting: true));
        list.Add("17-qonto-accounts-and-what-comes-in", "Qonto tab connected: the two accounts, receipts and VAT", c =>
            SettingsAsync(c, Shop(QontoStage.Connected), ShopNow, "Qonto", s => s.QontoFeed, scrollTo: "Accounts"));
        list.Add("18-qonto-bank-matching-with-receipts", "Bank Matching on the Qonto main account, with receipts", c =>
            BankMatchingAsync(c, Shop(QontoStage.Connected), "qonto:acc-main"));
        list.Add("19-qonto-sync-status", "Qonto tab: sync status", c =>
            SettingsAsync(c, Shop(QontoStage.Connected), ShopNow, "Qonto", s => s.QontoFeed, scrollTo: "Sync status"));
        list.Add("20-qonto-connection-ended", "Qonto tab after 90 days without a sync", c =>
            SettingsAsync(c, Shop(QontoStage.Expired), ShopNow, "Qonto", s => s.QontoFeed));
    }

    /// <summary>Opens Settings on Integrations and the provider's tab, as of the moment given.</summary>
    private static async Task SettingsAsync(ScreenContext context, SampleBusiness business, DateTime now, string tab,
        Func<SettingsModalViewModel, FeedConnectionViewModel> feed, bool connecting = false, string? scrollTo = null)
    {
        context.Use(business);
        // The dashboard behind the window is drawn again, so it shows the business rather than the screen before.
        context.ShowAppPage(PageNames.Dashboard);
        await context.WaitAsync(300);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(IntegrationsTab);
        settings.LoadFeeds(context.Data, now);
        await context.WaitAsync(700);

        // The debug build shows tabs that the released app keeps hidden.
        foreach (var item in context.All<TabItem>().Where(t => t.Header as string is "Steam" or "Mobile app"))
            item.IsVisible = false;

        var tabs = context.All<TabControl>().Last(t => t.Classes.Contains("sub-tabs"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().First(t => t.Header as string == tab);
        if (connecting)
            feed(settings).ShowConnecting();
        await context.WaitAsync(800);

        // The window keeps each tab's scroll position from the screen before.
        foreach (var scroller in context.All<ScrollViewer>())
            scroller.Offset = default;
        await context.WaitAsync(100);
        if (scrollTo != null)
            context.ScrollTo(scrollTo);
    }

    private static async Task<RevenuePageViewModel> RevenuePageAsync(ScreenContext context)
    {
        context.Use(Cafe(SquareStage.BeforeSync));
        context.ShowAppPage(PageNames.Revenue);
        await context.WaitAsync(900);
        var page = context.All<RevenuePage>().First();
        var revenue = (RevenuePageViewModel)page.DataContext!;
        revenue.ShowSquareBanner(CafeDays.Length, CafePreview().Payouts.Count);
        // Widens the ID column the way dragging its edge does, so the full sale numbers show.
        revenue.ColumnWidths.ResizeColumn("Id", 32);
        context.OnDone(() =>
        {
            revenue.SquareBannerVisible = false;
            revenue.ColumnWidths.ResetWidths();
        });
        return revenue;
    }

    private static async Task RevenueBannerAsync(ScreenContext context) => await RevenuePageAsync(context);

    private static async Task SquareReviewAsync(ScreenContext context, bool toEnd = false)
    {
        await RevenuePageAsync(context);
        var preview = App.SquareImportPreview!;
        _ = preview.ShowAsync(CafePreview(), context.Data, CafeClosedDays);
        context.OnDone(() => preview.CancelCommand.Execute(null));
        await context.WaitAsync(900);
        // The window keeps its scroll position from the screen before.
        foreach (var scroller in context.All<ScrollViewer>())
            scroller.Offset = default;
        await context.WaitAsync(100);
        if (toEnd)
            context.ScrollTo("Where it goes");
    }

    /// <summary>Opens Bank Matching on one connected account.</summary>
    private static async Task BankMatchingAsync(ScreenContext context, SampleBusiness business, string accountId)
    {
        context.Use(business);
        context.ShowAppPage(PageNames.BankMatching);
        await context.WaitAsync(700);
        var page = context.All<BankMatchingPage>().First();
        var matching = (BankMatchingPageViewModel)page.DataContext!;
        matching.Reload();
        matching.SelectedAccount = matching.Accounts.First(a => a.Id == accountId);
        await context.WaitAsync(500);
    }
}
