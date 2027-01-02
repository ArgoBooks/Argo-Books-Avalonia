using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static ArgoBooks.EsScreens.SampleSpain;

namespace ArgoBooks.EsScreens;

/// <summary>The Spain design's screens, drawn by the app's own pages and windows on 1 January 2027.</summary>
internal static class SpanishScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    public static void Register(ScreenList list)
    {
        list.Add("01-verifactu-settings", "Settings, E-invoicing: VERI*FACTU for Lucía Ferrer Puig", context => OpenSettingsAsync(context, toEnd: false));
        list.Add("01b-verifactu-settings-end", "Settings, E-invoicing: scrolled to the records and the declaración", context => OpenSettingsAsync(context, toEnd: true));
        list.Add("02-declaracion-responsable", "Declaración responsable window", context => OpenOverSettingsAsync(context, () => context.Shell.VerifactuDeclarationModalViewModel.Open()));
        list.Add("02b-declaracion-responsable-end", "Declaración responsable window, scrolled to the details still to fill in", async context =>
        {
            await OpenOverSettingsAsync(context, () => context.Shell.VerifactuDeclarationModalViewModel.Open());
            await context.WaitAsync(600);
            context.ScrollToEnd(context.All<ArgoBooks.Modals.VerifactuDeclarationModal>().First());
        });
        list.Add("03-verifactu-records", "VERI*FACTU records window with the chain", context => OpenOverSettingsAsync(context, () => context.Shell.VerifactuRecordsModalViewModel.Open()));

        list.Add("04-company-spain-section", "Edit Company: the Spain section for the designer", OpenCompanyAsync);
        list.Add("05-customer-withholds-irpf", "Customer window: Editorial Mar de Fons withholds IRPF", OpenCustomerAsync);
        list.Add("06-invoice-editor-irpf", "Invoice editor: a draft for Horchatería La Vall with IRPF at 7 %", OpenEditorAsync);
        list.Add("07-invoices-list", "Invoices page with the VERI*FACTU column", context =>
        {
            context.Use(SpanishBusiness.Designer);
            context.ShowAppPage("Invoices");
            // The page reads the plan when it is first made, before the sample business is switched to Premium.
            Page<InvoicesPageViewModel>("_invoicesPageViewModel").HasPremium = true;
        });

        list.Add("08-record-accepted", "VERI*FACTU details of F2026-0013, accepted", context => OpenDetailsAsync(context, ToCorrect));
        list.Add("08b-record-accepted-with-errors", "VERI*FACTU details of F2026-0014, accepted with errors", context => OpenDetailsAsync(context, ErrorInvoice));
        list.Add("09-factura-rectificativa-window", "Making a factura rectificativa for F2026-0013", OpenCorrectionAsync);

        list.AddDocument("10-factura-designer", "Printed factura F2026-0016 with the QR code and IRPF", document => PrintInvoiceAsync(document, SpanishBusiness.Designer, PrintedInvoice));
        list.AddDocument("11-factura-rectificativa", "Printed factura rectificativa R2026-0001", PrintNoteAsync);
        list.AddDocument("12-factura-shop", "Printed factura F2026-0023 from the shop, IVA at 10 %", document => PrintInvoiceAsync(document, SpanishBusiness.Shop, ShopPrintedInvoice));

        list.Add("13-aeat-returns-designer", "AEAT Returns page for the designer, 2026", context => ShowReturnsAsync(context, SpanishBusiness.Designer));
        list.Add("14-modelo-303-designer", "Modelo 303, fourth quarter 2026, designer", context => OpenReturnAsync(context, SpanishBusiness.Designer, "303", 4));
        list.Add("14b-modelo-303-designer-end", "Modelo 303, designer, scrolled to the result and how to file", context => OpenReturnAsync(context, SpanishBusiness.Designer, "303", 4, toEnd: true));
        list.Add("15-modelo-130-designer", "Modelo 130, fourth quarter 2026, designer", context => OpenReturnAsync(context, SpanishBusiness.Designer, "130", 4, open: "Income"));
        list.Add("15b-modelo-130-designer-end", "Modelo 130, designer, scrolled to the payment", context => OpenReturnAsync(context, SpanishBusiness.Designer, "130", 4, toEnd: true));

        list.Add("16-aeat-returns-shop", "AEAT Returns page for the shop, 2026", context => ShowReturnsAsync(context, SpanishBusiness.Shop));
        list.Add("17-modelo-303-shop", "Modelo 303, fourth quarter 2026, shop, with sales at 10 % opened out", context => OpenReturnAsync(context, SpanishBusiness.Shop, "303", 4, open: "Sales at 10%"));
        list.Add("17b-modelo-303-shop-end", "Modelo 303, shop, scrolled to the result", context => OpenReturnAsync(context, SpanishBusiness.Shop, "303", 4, toEnd: true));
        list.Add("18-modelo-111-shop", "Modelo 111, fourth quarter 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "111", 4, open: "Fees paid in money"));
        list.Add("19-modelo-115-shop", "Modelo 115, fourth quarter 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "115", 4, open: "Rent before IVA"));
        list.Add("20-modelo-390-shop", "Modelo 390 for 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "390", 0));
        list.Add("20b-modelo-390-shop-end", "Modelo 390, shop, scrolled to the results", context => OpenReturnAsync(context, SpanishBusiness.Shop, "390", 0, toEnd: true));
        list.Add("21-modelo-347-shop", "Modelo 347 for 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "347", 0));
        list.Add("22-modelo-190-shop", "Modelo 190 for 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "190", 0));
        list.Add("22b-modelo-180-shop", "Modelo 180 for 2026, shop", context => OpenReturnAsync(context, SpanishBusiness.Shop, "180", 0));

        list.Add("23-norma-43-bank-matching", "Bank Matching with the shop's Norma 43 statement for December", OpenNorma43Async);
    }

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    #region Settings

    private static async Task OpenSettingsAsync(ScreenContext context, bool toEnd)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("SalesTax");
        await context.WaitAsync(800);
        var settings = context.Shell.SettingsModalViewModel;
        settings.OpenWithTab(10);
        // The sample company keeps e-invoicing off, so the tab is loaded as a saved company file with a password would load it.
        settings.IsSampleCompany = false;
        settings.HasPremium = true;
        typeof(SettingsModalViewModel).GetProperty("HasPassword", Any)!.SetValue(settings, true);
        typeof(SettingsModalViewModel).GetMethod("LoadEInvoicingSettings", Any)!.Invoke(settings, [Data]);
        settings.SelectedTabIndex = 10;
        await context.WaitAsync(1200);
        if (toEnd)
            context.ScrollTo("Your records");
    }

    private static async Task OpenOverSettingsAsync(ScreenContext context, Action open)
    {
        await OpenSettingsAsync(context, toEnd: true);
        open();
    }

    #endregion

    #region Company, customer and invoice windows

    private static async Task OpenCompanyAsync(ScreenContext context)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("SalesTax");
        await context.WaitAsync(800);
        App.OpenEditCompanyModal();
        await context.WaitAsync(1200);
        context.ScrollTo("How you pay income tax and the facts your AEAT returns ask for. Your NIF is your tax registration's number, under Sales Tax.");
    }

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("Customers");
        await context.WaitAsync(800);
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        App.CustomerModalsViewModel!.OpenEditModal(page.Customers.Single(c => c.Id == Editorial));
    }

    private static async Task OpenEditorAsync(ScreenContext context)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("Invoices");
        await context.WaitAsync(800);
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        var editor = App.InvoiceModalsViewModel!;
        editor.ContinueDraftInvoice(page.Invoices.Single(i => i.Id == DraftId));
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

    private static Invoice Invoice(string number) => Data.Invoices.Single(i => i.InvoiceNumber == number);

    private static async Task OpenDetailsAsync(ScreenContext context, string number)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        context.Shell.EInvoiceDetailsModalViewModel.Open(Data, Invoice(number));
    }

    private static async Task OpenCorrectionAsync(ScreenContext context)
    {
        context.Use(SpanishBusiness.Designer);
        context.ShowAppPage("Invoices");
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        window.Open(Data, Invoice(ToCorrect), CorrectionKind.CreditPart);
        window.Rows[0].PriceText = "1000.00";
        window.ReasonText = "Descuento de 100 € pactado sobre la campaña de invierno.";
        await context.WaitAsync(300);
    }

    #endregion

    #region Printed documents

    private static InvoiceHtmlRenderer Renderer => new(SalesTaxRulesService.Shared);

    private static async Task PrintInvoiceAsync(DocumentContext document, SpanishBusiness business, string number)
    {
        Session.Use(business);
        var invoice = Invoice(number);
        var html = Renderer.RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, Data), Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }

    private static async Task PrintNoteAsync(DocumentContext document)
    {
        Session.Use(SpanishBusiness.Designer);
        var note = Data.CorrectionNotes!.Single(n => n.Number == RectifyingNote);
        var original = Data.GetInvoice(note.InvoiceId)!;
        var html = Renderer.RenderCorrectionNote(note, original, InvoiceTemplateFactory.TemplateOf(original, Data), Data, CurrencyInfo.GetSymbol("EUR"));
        await document.SavePrintedPageAsync(html);
    }

    /// <summary>The running session, which documents use to pick the business they print for.</summary>
    public static AppSession Session { get; set; } = null!;

    #endregion

    #region AEAT returns

    private static async Task ShowReturnsAsync(ScreenContext context, SpanishBusiness business)
    {
        context.Use(business);
        context.ShowAppPage("SalesTax");
        await context.WaitAsync(800);
    }

    private static async Task OpenReturnAsync(ScreenContext context, SpanishBusiness business, string model, int quarter, bool toEnd = false, string? open = null)
    {
        await ShowReturnsAsync(context, business);
        var period = SpainReturns.For(Data, 2026).Single(p => p.Code == model && p.Quarter == quarter);
        var window = context.Shell.SpainReturnModalViewModel;
        window.Open(period);
        if (open != null)
        {
            foreach (var line in window.Cards.SelectMany(c => c.Lines))
                line.IsExpanded = line.Label == open;
        }
        await context.WaitAsync(900);
        var modal = context.All<ArgoBooks.Modals.SpainReturnModal>().First();
        if (toEnd)
            context.ScrollToEnd(modal);
        else
            foreach (var scroller in modal.GetVisualDescendants().OfType<ScrollViewer>())
                scroller.Offset = default;
    }

    #endregion

    private static async Task OpenNorma43Async(ScreenContext context)
    {
        context.Use(SpanishBusiness.Shop);
        context.ShowAppPage("BankMatching");
        await context.WaitAsync(600);
        var file = Norma43Sample.Write(Path.Combine(AppContext.BaseDirectory, "sandbox-files"));
        var session = new Core.Models.BankMatching.BankImportSession
        {
            Id = "N43-2026-12",
            ImportedAt = new DateTime(2027, 1, 1, 9, 0, 0),
            SourceFileName = Path.GetFileName(file),
            Lines = Norma43Reader.Read(file)[0].Lines
        };
        Data.BankImportSessions.Add(session);
        context.OnDone(() => Data.BankImportSessions.Remove(session));
        var page = Page<BankMatchingPageViewModel>("_bankMatchingPageViewModel");
        // Oldest first, so the customers' transfers matched by their invoice numbers are in view.
        page.SortDirection = SortDirection.Ascending;
        context.OnDone(() => page.SortDirection = SortDirection.Descending);
        page.Reload();
        await context.WaitAsync(900);
    }
}
