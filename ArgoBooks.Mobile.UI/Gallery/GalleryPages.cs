using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Controls.Charts;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Mobile.UI.Gallery;

public partial class GalleryButtons : DetailPage
{
    public GalleryButtons()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<SegmentedControl>("Segments")!.Items = ["All", "Money in", "Money out"];
    }
}

public partial class GalleryInputs : DetailPage
{
    public GalleryInputs()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

public partial class GalleryAmount : DetailPage
{
    public GalleryAmount()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<SegmentedControl>("Kind")!.Items = ["Expense", "Revenue"];
    }
}

public partial class GalleryLists : DetailPage
{
    public GalleryLists()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

public partial class GalleryStatus : DetailPage
{
    public GalleryStatus()
    {
        AvaloniaXamlLoader.Load(this);
        var pills = this.FindControl<WrapPanel>("PendingPills")!;
        foreach (var state in Enum.GetValues<PendingState>().Where(s => s != PendingState.Held))
        {
            var item = new PendingItem { Id = state.ToString(), CompanyUid = "sample", Kind = PhoneOpKinds.ExpenseAdd, State = state };
            pills.Children.Add(new StatusPill { Pending = item, Margin = new Thickness(0, 0, 8, 8) });
        }

        var chips = this.FindControl<WrapPanel>("SyncChips")!;
        var now = MobileApp.Clock.Now;
        chips.Children.Add(new SyncChip { State = SyncChipState.UpToDate, UpdatedAt = now.AddMinutes(-2), Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.UpToDate, UpdatedAt = now.AddHours(-3), Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.Updating, Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.Offline, Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.Stale, UpdatedAt = now.AddDays(-3), Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.Disconnected, Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.NeedsUpdate, Margin = new Thickness(0, 0, 16, 0) });
        chips.Children.Add(new SyncChip { State = SyncChipState.OlderCopy, Margin = new Thickness(0, 0, 16, 0) });
    }
}

public partial class GalleryFeedback : DetailPage
{
    public GalleryFeedback()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

public partial class GalleryTabPage : TabPage
{
    public GalleryTabPage()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<SyncChip>("Sync")!.UpdatedAt = MobileApp.Clock.Now.AddMinutes(-2);
    }

    /// <summary>Scrolls once layout has run, so the screenshot shows the compact bar and the folded button.</summary>
    public static GalleryTabPage Scrolled()
    {
        var page = new GalleryTabPage();
        page.LayoutUpdated += ScrollOnce;
        return page;

        void ScrollOnce(object? sender, EventArgs e)
        {
            if (page.ScrollViewer is not { } scroller || scroller.Extent.Height <= scroller.Viewport.Height)
                return;
            page.LayoutUpdated -= ScrollOnce;
            scroller.Offset = new Vector(0, 220);
        }
    }
}

public partial class GalleryCharts : DetailPage
{
    public GalleryCharts()
    {
        AvaloniaXamlLoader.Load(this);
        var moneyIn = this.FindControl<KpiTile>("MoneyIn")!;
        moneyIn.Trend = [12.1, 14.8, 13.2, 15.9, 16.4, 18.4];
        var moneyOut = this.FindControl<KpiTile>("MoneyOut")!;
        moneyOut.Trend = [10.2, 12.6, 11.1, 12.9, 11.9, 11.4];
        var owed = this.FindControl<KpiTile>("Owed")!;
        owed.Trend = [4.1, 5.2, 4.8, 6.9, 5.5, 6.2];
        var margin = this.FindControl<KpiTile>("MarginTile")!;
        margin.Trend = [31, 35, 33, 39, 37, 38];

        this.FindControl<CashFlowChart>("CashFlow")!.Points =
        [
            new("Jul", 14_250m, 9_870m, "July 2026"),
            new("Aug", 16_900m, 12_400m, "August 2026"),
            new("Sep", 13_120m, 14_050m, "September 2026"),
            new("Oct", 17_480m, 11_230m, "October 2026"),
            new("Nov", 15_760m, 12_980m, "November 2026"),
            new("Dec", 18_420m, 11_385.40m, "December 2026")
        ];
    }
}

public partial class GalleryMeters : DetailPage
{
    public GalleryMeters()
    {
        AvaloniaXamlLoader.Load(this);
        (string Name, decimal Amount)[] spending =
        [
            ("Rent", 2_400m), ("Contractors", 1_860m), ("Software", 742.50m), ("Office supplies", 486.12m), ("Fuel", 312.40m), ("Everything else", 598.30m)
        ];
        var total = spending.Sum(s => s.Amount);
        var max = spending.Max(s => s.Amount);
        var meters = this.FindControl<StackPanel>("Meters")!;
        foreach (var (name, amount) in spending)
        {
            meters.Children.Add(new MeterRow
            {
                Label = name,
                Amount = amount,
                Fraction = (double)(amount / max),
                ShareText = $"{Math.Round(amount / total * 100):0}% of spending"
            });
        }

        this.FindControl<AgingBar>("Aging")!.Buckets =
        [
            new("Not due yet", 3_120m), new("1 to 30 days late", 1_460m), new("31 to 60 days late", 860m), new("61 to 90 days late", 400m), new("Over 90 days late", 400m)
        ];
    }
}

/// <summary>Every sync banner, fed from the fake books through BooksViewModel the way a screen gets them.</summary>
public sealed class GallerySync : DetailPage
{
    public GallerySync()
    {
        Title = "Sync notices";
        var model = new GallerySyncModel();
        DataContext = model;
        var stack = new StackPanel { Margin = new Thickness(16, 4, 16, 0), Spacing = 10 };
        Content = stack;
        Fill();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GallerySyncModel.Notices))
                Fill();
        };

        void Fill()
        {
            stack.Children.Clear();
            foreach (var notice in model.Notices)
            {
                stack.Children.Add(new Banner
                {
                    Text = notice.Text,
                    Kind = notice.Tone,
                    Icon = notice.Icon,
                    ActionText = notice.ActionText,
                    CanDismiss = notice.CanDismiss
                });
            }
            stack.Children.Add(new TextBlock { Text = "After a refresh with no connection", Classes = { "caption", "semibold", "secondary" }, Margin = new Thickness(0, 14, 0, 0) });
            stack.Children.Add(new TextBlock { Text = SyncNotices.OfflineText(model.Status), Classes = { "callout" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        }
    }
}

public sealed class GallerySyncModel : BooksViewModel
{
    public IReadOnlyList<SyncNotice> Notices => SyncNotices.All(Status);

    protected override void OnBooksChanged() => OnPropertyChanged(nameof(Notices));
}

internal static class GalleryModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        ScreenCatalog.Register("gallery-buttons", ctx => ctx.Page(new GalleryButtons()), "Buttons, icon buttons, chips, segmented control");
        ScreenCatalog.Register("gallery-inputs", ctx => ctx.Page(new GalleryInputs()), "Search, text fields, pickers, messages, sticky footer");
        ScreenCatalog.Register("gallery-amount", ctx => ctx.Page(new GalleryAmount()), "Amount pad in a full-screen flow");
        ScreenCatalog.Register("gallery-lists", ctx => ctx.Page(new GalleryLists()), "List rows in list cards, pills in rows, section headers, compact rows");
        ScreenCatalog.Register("gallery-status", ctx => ctx.Page(new GalleryStatus()), "Pills, item states, avatars, icon tiles, sync chip, banners");
        ScreenCatalog.Register("gallery-feedback", ctx => ctx.Page(new GalleryFeedback()), "Empty state, skeletons, money formats");
        ScreenCatalog.Register("gallery-charts", ctx => ctx.Page(new GalleryCharts()), "KPI tiles with sparklines, cash flow chart with callout");
        ScreenCatalog.Register("gallery-meters", ctx => ctx.Page(new GalleryMeters()), "Top spending meters, receivables by age");

        ScreenCatalog.Register("gallery-sync", ctx =>
        {
            var page = new GallerySync();
            var now = ctx.Now.UtcDateTime;
            ctx.Books.SetStatus(new SyncStatus
            {
                NeedsPairing = true,
                Problem = "Pair this phone again to read the latest books.",
                OlderCopy = true,
                OlderCopyGeneratedAt = now.AddDays(-9),
                CopyReplaced = true,
                ComputerNeedsUpdate = true,
                KindsNeedingUpdate = [PhoneOpKinds.TripAdd, PhoneOpKinds.PaymentRecord],
                Stale = true,
                BooksUpdatedAt = now.AddDays(-2),
                AsOf = now
            });
            return ctx.Page(page);
        }, "Sync banners from SyncNotices, delivered through BooksObserver after the page was built");

        ScreenCatalog.Register("gallery-tab-page", ctx => ctx.Shell(Routes.Transactions, nav => nav.Push(new GalleryTabPage(), "gallery/tab")),
            "A tab page: large title, sync chip, search, chips, date groups, extended FAB");
        ScreenCatalog.Register("gallery-tab-page-scrolled", ctx => ctx.Shell(Routes.Transactions, nav => nav.Push(GalleryTabPage.Scrolled(), "gallery/tab")),
            "The same page scrolled: compact title bar and the folded FAB");

        ScreenCatalog.Register("shell-home", ctx => ctx.Shell(Routes.Home), "The shell on Home before the Home feature lands");
        ScreenCatalog.Register("shell-transactions", ctx =>
        {
            ctx.Books.WithSamplePending();
            return ctx.Shell(Routes.Transactions);
        }, "Items waiting to send show as a count on the Scan button");
        ScreenCatalog.Register("shell-invoices", ctx => ctx.Shell(Routes.Invoices));
        ScreenCatalog.Register("shell-more", ctx => ctx.Shell(Routes.More));
        ScreenCatalog.Register("shell-pushed", ctx => ctx.Shell(Routes.Invoices, nav => nav.Open(Routes.Invoice("INV-1042"))), "A page pushed inside a tab");
        ScreenCatalog.Register("shell-quick-add", ctx => ctx.Shell(Routes.Home, nav => nav.Open(Routes.QuickAdd)), "Long press on Scan");
        ScreenCatalog.Register("shell-snackbar", ctx => ctx.Shell(Routes.Home, _ =>
        {
            MobileApp.Snackbars.ShowAndKeep("Receipt saved. It goes to your computer next.", "Undo");
        }), "A snackbar above the bar");
    }
}
