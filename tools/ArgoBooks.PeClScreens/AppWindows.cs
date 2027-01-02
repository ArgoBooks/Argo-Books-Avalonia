using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace ArgoBooks.PeClScreens;

/// <summary>Opens the app's own pages and windows the way a person reaches them, with every clock they read set to the sample's day.</summary>
internal static class AppWindows
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // The settings window's tabs, counted from General; the tool cannot see the app's own list of them.
    private const int EInvoicingTab = 10;

    public static CompanyData CurrentData => App.CompanyManager!.CompanyData!;

    public static Invoice Invoice(string id) => CurrentData.Invoices.Single(i => i.Id == id);

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    /// <summary>Makes the business the one on screen and sets every clock its windows read to the sample's day.</summary>
    public static async Task UseAsync(ScreenContext context, SampleBusiness business, DateTime now)
    {
        context.UseBusiness(business);
        Func<DateTime> today = () => now.Date;
        typeof(EInvoiceTexts).GetProperty("Today", Any)!.SetValue(null, today);
        typeof(EInvoicingSettingsViewModel).GetProperty("Today", Any)!.SetValue(null, today);
        typeof(ChileFoliosModalViewModel).GetProperty("Today", Any)!.SetValue(null, today);
        typeof(EInvoiceDetailsModalViewModel).GetField("_now", Any)!.SetValue(context.Shell.EInvoiceDetailsModalViewModel, (Func<DateTime>)(() => now));
        typeof(EInvoiceCorrectionModalViewModel).GetField("_today", Any)!.SetValue(context.Shell.EInvoiceCorrectionModalViewModel, today);
        await context.WaitAsync(100);
    }

    public static async Task OpenSettingsAsync(ScreenContext context, string? scrollTo)
    {
        context.ShowAppPage("Invoices");
        await context.WaitAsync(800);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(EInvoicingTab);
        // The sample company keeps e-invoicing off, so the tab is loaded as a saved company file with a password would load it.
        settings.IsSampleCompany = false;
        settings.HasPremium = true;
        typeof(SettingsModalViewModel).GetProperty("HasPassword", Any)!.SetValue(settings, true);
        typeof(SettingsModalViewModel).GetMethod("LoadEInvoicingSettings", Any)!.Invoke(settings, [CurrentData]);
        settings.SelectedTabIndex = EInvoicingTab;
        await context.WaitAsync(1200);
        if (scrollTo != null)
            context.ScrollTo(scrollTo);
    }

    public static async Task OpenCustomerAsync(ScreenContext context, string customerId, string scrollTo)
    {
        context.ShowAppPage("Customers");
        // The page keeps the list it read when it was first made, which may be the other sample business's.
        typeof(CustomersPageViewModel).GetMethod("LoadCustomers", Any)!.Invoke(Page<CustomersPageViewModel>("_customersPageViewModel"), null);
        await context.WaitAsync(800);
        var window = App.CustomerModalsViewModel!;
        window.OpenEditModal(new CustomerDisplayItem { Id = customerId });
        window.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    public static async Task OpenEditorAsync(ScreenContext context, string draftId, string? scrollTo = null)
    {
        context.ShowAppPage("Invoices");
        await context.WaitAsync(800);
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        var editor = App.InvoiceModalsViewModel!;
        editor.ContinueDraftInvoice(page.Invoices.Single(i => i.Id == draftId));
        await context.WaitAsync(1500);
        await PaintPaperAsync(context, editor.PreviewHtml);
        if (scrollTo != null)
            context.ScrollTo(scrollTo);
    }

    /// <summary>Draws the editor's page with Edge, the engine the app's web view uses, where the web view would be, since a window-less run has none.</summary>
    private static async Task PaintPaperAsync(ScreenContext context, string html)
    {
        var preview = context.All<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var root = preview.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "RootPanel");
        var width = (int)Math.Round(root.Bounds.Width);
        var height = (int)Math.Round(root.Bounds.Height);
        var background = context.IsDark ? "#1f2937" : "#e5e7eb";
        var page = html.Replace("</head>", $"<style>html,body{{background:{background} !important;}} body{{padding:24px 0 !important;}}</style></head>");
        var png = await Edge.PictureAsync(page, width, height, 1.5);
        var picture = new Image
        {
            Source = new Bitmap(png),
            Stretch = Stretch.Fill,
            Width = width,
            Height = height,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        root.Children.Add(picture);
        context.OnDone(() => root.Children.Remove(picture));
    }

    public static async Task ShowInvoicesAsync(ScreenContext context)
    {
        context.ShowAppPage("Invoices");
        // The page reads the plan when it is first made, before the sample business is switched to Premium.
        Page<InvoicesPageViewModel>("_invoicesPageViewModel").HasPremium = true;
        await context.WaitAsync(1000);
    }

    public static async Task OpenDetailsAsync(ScreenContext context, string id, Action<EInvoiceDetailsModalViewModel>? then = null, string? scrollTo = null)
    {
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceDetailsModalViewModel;
        window.Open(CurrentData, Invoice(id));
        then?.Invoke(window);
        if (scrollTo == null)
            return;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    public static async Task OpenCorrectionAsync(ScreenContext context, string id, CorrectionKind kind, Action<EInvoiceCorrectionModalViewModel> fill,
        string? scrollTo = null)
    {
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        window.Open(CurrentData, Invoice(id), kind);
        fill(window);
        await context.WaitAsync(300);
        if (scrollTo == null)
            return;
        await context.WaitAsync(900);
        context.ScrollTo(scrollTo);
    }

    public static async Task<T> OnUiAsync<T>(Func<T> make) => await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(make);
}
