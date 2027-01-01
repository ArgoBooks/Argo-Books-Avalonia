using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static ArgoBooks.PkScreens.SamplePakistan;

namespace ArgoBooks.PkScreens;

/// <summary>The Pakistan design's screens, drawn by the app's own pages and windows on the sample's 8 February 2027.</summary>
internal static class PakistanScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // The settings window's tabs, counted from General; the tool cannot see the app's own list of them.
    private const int EInvoicingTab = 10;

    /// <summary>Half past ten on the sample's Monday, for the windows that count IRIS's 72 hours.</summary>
    private static readonly DateTime Now = Today.AddHours(10).AddMinutes(30);

    public static void Register(ScreenList list)
    {
        list.Add("01-fbr-settings", "Settings, E-invoicing: FBR Digital Invoicing for Zarnigar Textiles", context => OpenSettingsAsync(context, scrollTo: null));
        list.Add("01b-fbr-settings-pral", "Settings, E-invoicing: PRAL, the whitelisted address, both tokens and the sandbox scenarios",
            context => OpenSettingsAsync(context, scrollTo: "Connecting through PRAL"));

        list.Add("02-customer-registered", "Customer window: Seaview Uniforms in Karachi, registered and active with FBR",
            context => OpenCustomerAsync(context, Seaview));
        list.Add("02b-customer-unregistered", "Customer window: Bilal Tailors, not registered, with the owner's CNIC",
            context => OpenCustomerAsync(context, Bilal));

        list.Add("03-invoice-editor-registered", "Invoice editor: drill and khaddar for Seaview Uniforms, Punjab to Sindh",
            context => OpenEditorAsync(context, RegisteredDraftId));
        list.Add("03b-invoice-editor-unregistered", "Invoice editor: lawn and cambric for Bilal Tailors, with 4% further tax",
            context => OpenEditorAsync(context, UnregisteredDraftId));
        list.Add("04-invoices-list", "Invoices page with the FBR column and the refused invoice", ShowInvoicesAsync);

        list.Add("05-fbr-posted", "FBR details of STI-2027-0011, posted on Saturday and still open to cancelling in IRIS",
            context => OpenDetailsAsync(context, PostedInvoice));
        list.Add("05b-fbr-refused", "FBR details of STI-2027-0010, refused with error 0106", context => OpenDetailsAsync(context, RefusedInvoice));
        list.Add("05c-fbr-debit-note", "FBR details of debit note DN-2027-0001 against STI-2027-0005", OpenNoteDetailsAsync);
        list.Add("06-debit-note", "Debit note window: 60 m of lawn returned from STI-2027-0008", context => OpenDebitNoteAsync(context, toEnd: false));
        list.Add("06b-debit-note-totals", "Debit note window, scrolled to the amounts before and after", context => OpenDebitNoteAsync(context, toEnd: true));

        list.AddDocument("07-printed-invoice", "Printed sales tax invoice STI-2027-0011 with FBR's number and QR code",
            document => PrintAsync(document, PostedInvoice));
        list.AddDocument("07b-printed-invoice-unregistered", "Printed sales tax invoice STI-2027-0007 to an unregistered tailor, with further tax",
            document => PrintAsync(document, UnregisteredInvoice));
        list.AddDocument("07c-printed-debit-note", "Printed debit note DN-2027-0001", PrintDebitNoteAsync);

        list.Add("08-sales-tax", "Sales Tax page with the monthly FBR returns", ShowSalesTaxAsync);
        list.Add("09-str7-january", "Sales tax return (STR-7) for January 2027", context => OpenReturnAsync(context, toEnd: false));
        list.Add("09b-str7-january-end", "STR-7 for January 2027, scrolled to the tax payable", context => OpenReturnAsync(context, toEnd: true));
        list.Add("10-annex-c-january", "Annex-C for January 2027, the invoices FBR has", context => OpenAnnexCAsync(context, toEnd: false));
        list.Add("10b-annex-c-january-end", "Annex-C for January 2027, scrolled to the totals", context => OpenAnnexCAsync(context, toEnd: true));
    }

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    private static Invoice Invoice(string id) => Data.Invoices.Single(i => i.Id == id);

    /// <summary>Gives a window or page the sample's day, since the machine's clock is weeks before it.</summary>
    private static void UseSampleToday(object viewModel, string field = "_today", DateTime? at = null) =>
        viewModel.GetType().GetField(field, Any)!.SetValue(viewModel, (Func<DateTime>)(() => at ?? Today));

    private static async Task ShowInvoicesAsync(ScreenContext context)
    {
        context.ShowAppPage("Invoices");
        // The page reads the plan when it is first made, before the sample business is switched to Premium.
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        page.HasPremium = true;
        await context.WaitAsync(300);
        // The cards count from the computer's clock, so they are worked out again for the sample's 8 February.
        var month = new DateTime(Today.Year, Today.Month, 1);
        page.PaidThisMonth = ArgoBooks.Services.CurrencyService.Format(Data.Payments
            .Where(p => p.Date >= month && p.Date <= Today && !p.IsRefund).Sum(p => p.Amount));
        page.DueThisWeekCount = Data.Invoices.Count(i => i.Status == InvoiceStatus.Sent && i.DueDate >= Today && i.DueDate <= Today.AddDays(7));
        await context.WaitAsync(200);
    }

    #region Settings, customer and editor

    private static async Task OpenSettingsAsync(ScreenContext context, string? scrollTo)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(800);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(EInvoicingTab);
        // The sample company keeps e-invoicing off, so the tab is loaded as a saved company file with a password would load it.
        settings.IsSampleCompany = false;
        settings.HasPremium = true;
        typeof(SettingsModalViewModel).GetProperty("HasPassword", Any)!.SetValue(settings, true);
        typeof(SettingsModalViewModel).GetMethod("LoadEInvoicingSettings", Any)!.Invoke(settings, [Data]);
        settings.SelectedTabIndex = EInvoicingTab;
        await context.WaitAsync(1200);
        if (scrollTo != null)
            context.ScrollTo(scrollTo);
    }

    private static async Task OpenCustomerAsync(ScreenContext context, string id)
    {
        context.ShowAppPage("Customers");
        await context.WaitAsync(800);
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        App.CustomerModalsViewModel!.OpenEditModal(page.Customers.Single(c => c.Id == id));
        App.CustomerModalsViewModel.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(600);
        context.ScrollTo("ID", margin: 0);
    }

    private static async Task OpenEditorAsync(ScreenContext context, string draftId)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(800);
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        var editor = App.InvoiceModalsViewModel!;
        editor.ContinueDraftInvoice(page.Invoices.Single(i => i.Id == draftId));
        // The trader takes bank transfers only, so the payment portal's sign-in, which a window-less run can't reach, is skipped.
        editor.IsPortalReady = true;
        await context.WaitAsync(1500);
        await PaintPaperAsync(context, editor.PreviewHtml);
    }

    /// <summary>Draws the editor's page with Edge, the engine the app's web view uses, where the web view would be, since a window-less run has none.</summary>
    private static async Task PaintPaperAsync(ScreenContext context, string html)
    {
        var preview = context.All<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var root = preview.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "RootPanel");
        var width = (int)Math.Round(root.Bounds.Width);
        var height = (int)Math.Round(root.Bounds.Height);
        var background = context.IsDark ? "#1f2937" : "#e5e7eb";
        var page = html.Replace("</head>", $"<style>html,body{{background:{background} !important;}} body{{padding:24px 0 !important;}} .page{{padding:9mm;box-shadow:0 1px 4px rgba(0,0,0,.25);}}</style></head>");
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

    #endregion

    #region FBR details and the debit note

    private static async Task OpenDetailsAsync(ScreenContext context, string id)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceDetailsModalViewModel;
        UseSampleToday(window, "_now", Now);
        window.Open(Data, Invoice(id));
    }

    private static async Task OpenNoteDetailsAsync(ScreenContext context)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceDetailsModalViewModel;
        UseSampleToday(window, "_now", Now);
        window.Open(Data, CorrectionNotes.For(Data, ReturnedInvoice).Single());
    }

    private static async Task OpenDebitNoteAsync(ScreenContext context, bool toEnd)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        UseSampleToday(window);
        window.Open(Data, Invoice(ToCorrect), CorrectionKind.CreditPart);
        window.Rows[0].QuantityText = "940";
        window.ReasonText = "60 m of lawn returned: a shade variation across the piece, agreed with Tariq Garments on 6 February.";
        await context.WaitAsync(600);
        if (toEnd)
            context.ScrollToEnd(context.All<EInvoiceCorrectionModal>().First());
    }

    #endregion

    #region Printed invoices

    private static async Task PrintAsync(DocumentContext document, string id)
    {
        var invoice = Invoice(id);
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, Data), Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }

    private static async Task PrintDebitNoteAsync(DocumentContext document)
    {
        var note = CorrectionNotes.For(Data, ReturnedInvoice).Single();
        await document.SavePrintedPageAsync(FbrInvoiceHtml.RenderDebitNote(Data, note, Invoice(ReturnedInvoice)));
    }

    #endregion

    #region Sales tax return

    private static async Task ShowSalesTaxAsync(ScreenContext context)
    {
        context.ShowAppPage("SalesTax");
        await context.WaitAsync(300);
        var page = Page<SalesTaxPageViewModel>("_salesTaxPageViewModel");
        UseSampleToday(page);
        page.Reload();
        await context.WaitAsync(600);
    }

    private static async Task OpenReturnAsync(ScreenContext context, bool toEnd)
    {
        await ShowSalesTaxAsync(context);
        var page = Page<SalesTaxPageViewModel>("_salesTaxPageViewModel");
        page.SeeFormCommand.Execute(page.Periods.Single(p => p.Period.Start == new DateTime(2027, 1, 1)));
        await context.WaitAsync(900);
        if (toEnd)
            context.ScrollToEnd(context.All<SalesTaxFormModal>().First());
    }

    private static async Task OpenAnnexCAsync(ScreenContext context, bool toEnd)
    {
        await OpenReturnAsync(context, toEnd: false);
        App.SalesTaxModalsViewModel!.FormModal.SeeAnnexCCommand.Execute(null);
        await context.WaitAsync(900);
        if (toEnd)
            context.ScrollToEnd(context.All<FbrAnnexCModal>().First());
    }

    #endregion
}
