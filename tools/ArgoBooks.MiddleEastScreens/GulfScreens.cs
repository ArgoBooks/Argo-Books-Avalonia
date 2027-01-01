using System.Reflection;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Printing;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using static ArgoBooks.MiddleEastScreens.SampleGulf;

namespace ArgoBooks.MiddleEastScreens;

/// <summary>The Saudi and UAE design's screens, drawn by the app's own pages and windows, in English and, for the Saudi ones, in Arabic too.</summary>
internal static class GulfScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private const int EInvoicingTab = 10;
    private const int IntegrationsTab = 12;

    public static void Register(ScreenList list)
    {
        Both(list, "01-zatca-settings-before-connecting", "Settings, E-invoicing: the Riyadh shop before it connects to ZATCA",
            (context, _) => OpenSettingsAsync(context, SampleBusiness.Riyadh, null, BeforeConnecting));
        Both(list, "02-zatca-connect-code", "Connect with ZATCA: typing the one-time code from the Fatoora portal",
            (context, _) => OpenConnectAsync(context, window => window.Code = "483920"));
        Both(list, "03-zatca-compliance-checks", "Connect with ZATCA: the compliance checks running on six sample documents",
            (context, _) => OpenConnectAsync(context, window =>
            {
                window.Code = "483920";
                for (var i = 0; i < window.Checks.Count; i++)
                    window.Checks[i].State = i < 4 ? ZatcaCheckState.Passed : i == 4 ? ZatcaCheckState.Running : ZatcaCheckState.Waiting;
                window.ShowChecking("ZATCA is checking six sample documents signed on this computer...".Translate());
            }));
        Both(list, "04-zatca-connected", "Connect with ZATCA: the production certificate in place",
            (context, _) => OpenConnectAsync(context, window => window.ShowDone(ConnectedUnit())));
        Both(list, "05-zatca-settings-connected", "Settings, E-invoicing: this computer connected as a unit, with its certificate and chain",
            (context, _) => OpenSettingsAsync(context, SampleBusiness.Riyadh, "This computer with ZATCA"));
        Both(list, "06-customer-national-address", "Customer window: Al Murooj Hospitality's Arabic name and national address",
            (context, _) => OpenCustomerAsync(context, SampleBusiness.Riyadh, MuroojId, "Legal name in Arabic"));
        Both(list, "07-invoices-zatca-statuses", "Invoices page with each invoice's ZATCA status",
            (context, _) => ShowInvoicesAsync(context, SampleBusiness.Riyadh));
        Both(list, "08-tax-invoice-cleared", "E-invoice details: tax invoice NSM-2027-0046, cleared by ZATCA",
            (context, _) => OpenDetailsAsync(context, SampleBusiness.Riyadh, ClearedInvoiceId));
        Both(list, "09-simplified-invoice-waiting", "E-invoice details: a simplified invoice waiting to be reported within 24 hours",
            (context, _) => OpenDetailsAsync(context, SampleBusiness.Riyadh, WaitingInvoiceId));
        Both(list, "10-invoice-rejected", "E-invoice details: a tax invoice ZATCA rejected for a missing building number",
            (context, _) => OpenDetailsAsync(context, SampleBusiness.Riyadh, RejectedInvoiceId));
        Both(list, "11-credit-note-reason", "Credit note on NSM-2027-0046 for five returned gift boxes, with ZATCA's reason",
            (context, _) => OpenCorrectionAsync(context, SampleBusiness.Riyadh, ClearedInvoiceId, 1, "15", null, "Five gift boxes sent back unopened"));

        list.AddDocument("12-tax-invoice", "Tax invoice NSM-2027-0046 to Al Murooj Hospitality, in Arabic and English", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Riyadh);
                return GulfInvoicePdf.Render(SaudiPrintout.Invoice(data, data.Invoices.Single(i => i.Id == ClearedInvoiceId)));
            })));
        list.AddDocument("13-simplified-tax-invoice", "Simplified tax invoice NSM-2027-0045 for a shop customer", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Riyadh);
                return GulfInvoicePdf.Render(SaudiPrintout.Invoice(data, data.Invoices.Single(i => i.Id == ReportedInvoiceId)));
            })));
        list.AddDocument("14-credit-note", "Credit note NSM-CN-2027-0004 for 40 returned bottles", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Riyadh);
                var note = AmenityCreditNote(data);
                return GulfInvoicePdf.Render(SaudiPrintout.Note(data, note, data.Invoices.Single(i => i.Id == note.InvoiceId)));
            })));

        Both(list, "15-salla-connect", "Settings, Integrations: connecting the Salla store with the code from the Argo Books app in Salla",
            (context, _) => OpenSallaSettingsAsync(context, connected: false));
        Both(list, "16-salla-connected", "Settings, Integrations: the Salla store connected, with what Sync now brings in",
            (context, _) => OpenSallaSettingsAsync(context, connected: true));
        Both(list, "17-revenue-salla-banner", "Revenue page: new Salla orders waiting to be brought in",
            (context, _) => ShowRevenueAsync(context, bringIn: false));
        Both(list, "18-salla-bring-in", "Bring in from Salla: the orders, VAT, fees and payouts before they are saved",
            (context, _) => ShowRevenueAsync(context, bringIn: true));

        list.Add("19-uae-settings-connected", "Settings, E-invoicing: the Dubai firm connected to A-Cube, with its TRN, trade licence, emirate and size",
            context => OpenSettingsAsync(context, SampleBusiness.Dubai, null));
        list.Add("20-uae-settings-provider-account", "Settings, E-invoicing: the start date and the firm's own A-Cube account",
            context => OpenSettingsAsync(context, SampleBusiness.Dubai, "Issue e-invoices from"));
        list.Add("21-uae-customer-on-network", "Customer window: Al Dhafra Freight, on the UAE e-invoicing network",
            context => OpenCustomerAsync(context, SampleBusiness.Dubai, DhafraId, "Legal registration"));
        list.Add("22-uae-customer-not-on-network", "Customer window: Saffron Lane Restaurants, not on the network yet",
            context => OpenCustomerAsync(context, SampleBusiness.Dubai, SaffronId, "Legal registration"));
        list.Add("23-uae-send-invoice", "Sending invoice MB-2027-0014 through A-Cube, with the transaction type and checks",
            context => OpenSendAsync(context));
        list.Add("24-uae-invoices-statuses", "Invoices page with each invoice's UAE e-invoicing status",
            context => ShowInvoicesAsync(context, SampleBusiness.Dubai));
        list.Add("25-uae-invoice-delivered-accepted", "E-invoice details: MB-2027-0013 delivered, reported and accepted by the buyer",
            context => OpenDetailsAsync(context, SampleBusiness.Dubai, DeliveredInvoiceId));
        list.Add("26-uae-invoice-reported-only", "E-invoice details: MB-2027-0009 to a customer not on the network, reported to the FTA only",
            context => OpenDetailsAsync(context, SampleBusiness.Dubai, ReportedOnlyInvoiceId));
        list.Add("27-uae-credit-note-reason", "Credit note on MB-2027-0013 for two network points not installed, with its reason code",
            context => OpenCorrectionAsync(context, SampleBusiness.Dubai, DeliveredInvoiceId, 0, "14", "DL8.61.1.A", "Two network points in the store room not installed"));

        list.AddDocument("28-uae-tax-invoice", "Tax invoice MB-2027-0009, as Saffron Lane receives it while off the network", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                var data = App.CompanyManager!.CompanyData!;
                Apply(data, SampleBusiness.Dubai);
                var bytes = GulfInvoicePdf.Render(UaePrintout.Invoice(data, data.Invoices.Single(i => i.Id == ReportedOnlyInvoiceId)));
                Apply(data, SampleBusiness.Riyadh);
                return bytes;
            })));
    }

    /// <summary>Adds a screen in English and the same screen in Arabic, right to left.</summary>
    private static void Both(ScreenList list, string name, string description, Func<ScreenContext, bool, Task> show)
    {
        list.Add(name, description, context => show(context, false));
        list.Add(name + "-arabic", description + ", in Arabic", async context =>
        {
            await context.UseArabicAsync();
            await show(context, true);
        });
    }

    // Each screen sets the clocks the e-invoicing windows read, so the figures are those of the design's day.
    private static void SetClocks(ScreenContext context, DateTime now)
    {
        Func<DateTime> clock = () => now;
        typeof(EInvoiceDetailsModalViewModel).GetField("_now", Any)!.SetValue(context.Shell.EInvoiceDetailsModalViewModel, clock);
        Func<DateTime> today = () => now.Date;
        typeof(EInvoiceCorrectionModalViewModel).GetField("_today", Any)!.SetValue(context.Shell.EInvoiceCorrectionModalViewModel, today);
    }

    private static async Task<T> OnUiAsync<T>(Func<T> make) => await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(make);

    private static Task UseAsync(ScreenContext context, SampleBusiness business)
    {
        context.UseBusiness(business);
        SetClocks(context, business == SampleBusiness.Riyadh ? RiyadhNow : DubaiNow);
        if (business == SampleBusiness.Dubai)
            context.OnDone(() => context.UseBusiness(SampleBusiness.Riyadh));
        return context.WaitAsync(100);
    }

    private static async Task OpenSettingsAsync(ScreenContext context, SampleBusiness business, string? scrollTo,
        Action<Core.Data.CompanyData>? change = null)
    {
        await UseAsync(context, business);
        change?.Invoke(App.CompanyManager!.CompanyData!);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(300);
        context.Shell.SettingsModalViewModel.OpenWithTab(EInvoicingTab);
        context.OnDone(() => context.Shell.SettingsModalViewModel.IsOpen = false);
        await context.WaitAsync(1200);
        // The window keeps its scroll from the screen before, so a screen of the top scrolls back to the tab's title.
        context.ScrollTo(scrollTo ?? (business == SampleBusiness.Riyadh ? "Fatoora" : "UAE e-invoicing"));
    }

    private static async Task OpenConnectAsync(ScreenContext context, Action<ZatcaConnectModalViewModel> then)
    {
        await OpenSettingsAsync(context, SampleBusiness.Riyadh, null, BeforeConnecting);
        var window = context.Shell.ZatcaConnectModalViewModel;
        window.Open(App.CompanyManager!.CompanyData!);
        then(window);
        context.OnDone(() => window.IsOpen = false);
        await context.WaitAsync(600);
    }

    private static async Task OpenCustomerAsync(ScreenContext context, SampleBusiness business, string customerId, string scrollTo)
    {
        await UseAsync(context, business);
        context.ShowAppPage(PageNames.Customers);
        await context.WaitAsync(500);
        var window = context.Shell.CustomerModalsViewModel;
        window.OpenEditModal(new CustomerDisplayItem { Id = customerId });
        window.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(1000);
        context.ScrollTo(scrollTo);
    }

    private static async Task ShowInvoicesAsync(ScreenContext context, SampleBusiness business)
    {
        await UseAsync(context, business);
        // Beside the open sidebar the e-invoice column leaves too little room for a whole invoice number, so the sidebar is folded the way a user would fold it.
        var sidebar = context.Shell.SidebarViewModel;
        sidebar.IsCollapsed = true;
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(1200);
        // Widens the Invoice column the way dragging its edge does, so the full numbers show.
        App.InvoicesColumnWidths.ResizeColumn("Id", 20);
        context.OnDone(() =>
        {
            sidebar.IsCollapsed = false;
            App.InvoicesColumnWidths.ResetWidths();
        });
        await context.WaitAsync(300);
    }

    private static async Task OpenDetailsAsync(ScreenContext context, SampleBusiness business, string invoiceId)
    {
        await UseAsync(context, business);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        var data = App.CompanyManager!.CompanyData!;
        context.Shell.EInvoiceDetailsModalViewModel.Open(data, data.Invoices.Single(i => i.Id == invoiceId));
    }

    private static async Task OpenCorrectionAsync(ScreenContext context, SampleBusiness business, string invoiceId, int line, string quantity,
        string? reason, string reasonText)
    {
        await UseAsync(context, business);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        var data = App.CompanyManager!.CompanyData!;
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        window.Open(data, data.Invoices.Single(i => i.Id == invoiceId), CorrectionKind.CreditPart);
        window.Rows[line].QuantityText = quantity;
        if (reason != null)
            window.GulfReason = window.GulfReasons.Single(r => r.Value == reason);
        window.ReasonText = reasonText;
    }

    private static async Task OpenSendAsync(ScreenContext context)
    {
        await UseAsync(context, SampleBusiness.Dubai);
        context.ShowAppPage(PageNames.Invoices);
        await context.WaitAsync(800);
        var data = App.CompanyManager!.CompanyData!;
        context.Shell.UaeSendModalViewModel.Open(data, data.Invoices.Single(i => i.Id == DraftInvoiceId));
    }

    private static async Task OpenSallaSettingsAsync(ScreenContext context, bool connected)
    {
        await UseAsync(context, SampleBusiness.Riyadh);
        if (connected)
            ConnectSalla(App.CompanyManager!.CompanyData!);
        context.ShowAppPage(PageNames.Revenue);
        await context.WaitAsync(300);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(IntegrationsTab);
        context.OnDone(() => settings.IsOpen = false);
        await context.WaitAsync(800);
        // The integrations sit in a tab strip of their own inside the Integrations tab, with Salla third after Stripe and Shopify.
        var inner = context.All<TabControl>().Last(t => t.ItemCount >= 4);
        inner.SelectedIndex = 2;
        // The Steam tab shows only in debug builds, which the screens tool is.
        foreach (var steam in inner.Items.OfType<TabItem>().Where(t => t.Header?.ToString() == "Steam"))
            steam.IsVisible = false;
        if (!connected)
            settings.SallaCodeInput = "K7Q-4MX";
        await context.WaitAsync(900);
    }

    private static async Task ShowRevenueAsync(ScreenContext context, bool bringIn)
    {
        await UseAsync(context, SampleBusiness.Riyadh);
        ConnectSalla(App.CompanyManager!.CompanyData!);
        // The server's Salla endpoints don't exist yet, so the store's waiting orders come from the sample.
        var reader = typeof(SallaSync).GetProperty("Reader", Any)!;
        reader.SetValue(null, new Func<Core.Data.CompanyData, Task<SallaPendingPage?>>(_ => Task.FromResult<SallaPendingPage?>(SallaWaiting())));
        context.OnDone(() => reader.SetValue(null, null));
        context.ShowAppPage(PageNames.Revenue);
        await context.WaitAsync(1500);
        App.RevenueColumnWidths.ResizeColumn("Id", 26);
        App.RevenueColumnWidths.ResizeColumn("Customer", 40);
        context.OnDone(() => App.RevenueColumnWidths.ResetWidths());
        // The card converts at the computer's own date, which has no rates for the sample's January, so it shows the sales in riyals directly.
        if (typeof(App).GetField("_revenuePageViewModel", Any)?.GetValue(null) is RevenuePageViewModel page)
            page.TotalMonthlyRevenue = CurrencyService.Format(App.CompanyManager!.CompanyData!.Revenues
                .Where(r => r.Date >= new DateTime(2027, 1, 1) && r.Date <= RiyadhNow).Sum(r => r.Total));
        await context.WaitAsync(300);
        if (!bringIn)
            return;
        context.Shell.SettingsModalViewModel.SyncSallaCommand.Execute(null);
        await context.WaitAsync(1200);
    }
}
