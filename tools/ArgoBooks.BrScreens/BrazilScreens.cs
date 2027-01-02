using System.Reflection;
using ArgoBooks.Controls;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using static ArgoBooks.BrScreens.SampleBrazil;

namespace ArgoBooks.BrScreens;

/// <summary>The Brazil design's screens, drawn by the app's own pages and windows on the sample's 14 April 2027.</summary>
internal static class BrazilScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    // The settings window's tabs, counted from General; the tool cannot see the app's own list of them.
    private const int EInvoicingTab = 10;

    public static void Register(ScreenList list)
    {
        list.Add("01-nfse-settings", "Settings, E-invoicing: NFS-e Nacional for Lume Comunicação", context => OpenSettingsAsync(context, scrollTo: null));
        list.Add("01b-nfse-settings-regime", "Settings, E-invoicing: the city, DPS series, tax regime and main service",
            context => OpenSettingsAsync(context, scrollTo: "City you issue from"));
        list.Add("01c-nfse-settings-certificate", "Settings, E-invoicing: the e-CNPJ certificate, first steps and invoice numbers",
            context => OpenSettingsAsync(context, scrollTo: "Signing in to the Sefin Nacional"));
        list.Add("01d-nfse-settings-outside-simples", "Settings, E-invoicing: a São Paulo company outside the Simples Nacional is told the city issues its notes",
            OpenOutsideSimplesAsync);

        list.Add("02-customer-withholds-iss", "Customer window: Agromáquinas in Campinas, which withholds ISS", OpenCustomerAsync);
        list.Add("03-invoice-editor-local", "Invoice editor: a draft for the bakery in São Paulo, ISS paid in the DAS",
            context => OpenEditorAsync(context, LocalDraftId, scrollTo: null));
        list.Add("03b-invoice-editor-iss-withheld", "Invoice editor: a fair stand in Campinas, where the customer withholds ISS",
            context => OpenEditorAsync(context, FairDraftId, scrollTo: "ISSQN"));
        list.Add("04-invoices-list", "Invoices page with the NFS-e column", ShowInvoicesAsync);

        list.Add("05-nfse-issued", "NFS-e details of invoice 198, ISS withheld by the customer", context => OpenDetailsAsync(context, WithheldInvoice));
        list.Add("05b-nfse-cancelled", "NFS-e details of invoice 192, cancelled", context => OpenDetailsAsync(context, CancelledInvoice));
        list.Add("05c-dps-refused", "NFS-e details of invoice 203, refused by the Sefin Nacional", context => OpenDetailsAsync(context, RejectedInvoice));
        list.Add("06-cancel-nfse", "Cancelling NFS-e 26 because the photo shoot didn't happen", OpenCancelAsync);
        list.Add("07-replace-nfse", "Replacing NFS-e 23 with a substitute that corrects its description", context => OpenReplaceAsync(context, toEnd: false));
        list.Add("07b-replace-nfse-totals", "Replacing NFS-e 23, scrolled to the amounts before and after", context => OpenReplaceAsync(context, toEnd: true));

        list.AddDocument("08-danfse-local", "Printed DANFSe of NFS-e 18, a São Paulo retainer", document => PrintAsync(document, LocalInvoice));
        list.AddDocument("08b-danfse-out-of-town", "Printed DANFSe of NFS-e 21, for the brewery in Curitiba", document => PrintAsync(document, OutOfTownInvoice));
        list.AddDocument("08c-danfse-iss-withheld", "Printed DANFSe of NFS-e 22, ISS withheld for Campinas", document => PrintAsync(document, WithheldInvoice));
        list.AddDocument("08d-danfse-cancelled", "Printed DANFSe of NFS-e 16, cancelled", document => PrintAsync(document, CancelledInvoice));

        list.Add("09-simples-nacional", "Simples Nacional page with the DAS by month", ShowSimplesAsync);
        list.Add("10-das-march", "DAS for March 2027, how it is worked out", context => OpenDasAsync(context, toEnd: false));
        list.Add("10b-das-march-end", "DAS for March 2027, scrolled to the split and the total", context => OpenDasAsync(context, toEnd: true));

        list.Add("11-reports-dominio", "Reports page with Domínio Export under For your accountant", async context =>
        {
            context.ShowAppPage("Reports");
            await context.WaitAsync(900);
            context.ScrollTo("For your accountant");
        });
        list.Add("12-dominio-export", "Domínio Export window for March 2027", context => OpenDominioAsync(context, toEnd: false));
        list.Add("12b-dominio-export-end", "Domínio Export window, scrolled to the accounts and the file", context => OpenDominioAsync(context, toEnd: true));
    }

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    private static Invoice Invoice(string id) => Data.Invoices.Single(i => i.Id == id);

    private static async Task ShowInvoicesAsync(ScreenContext context)
    {
        context.ShowAppPage("Invoices");
        // The page reads the plan when it is first made, before the sample business is switched to Premium.
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        page.HasPremium = true;
        await context.WaitAsync(300);
        // The cards count from the computer's clock, so they are worked out again for the sample's 14 April.
        var month = new DateTime(Today.Year, Today.Month, 1);
        page.PaidThisMonth = ArgoBooks.Services.CurrencyService.Format(Data.Payments
            .Where(p => p.Date >= month && p.Date <= Today).Select(p => p.InvoiceId).Distinct().Sum(id => Invoice(id).Total));
        page.DueThisWeekCount = Data.Invoices.Count(i => i.Status == InvoiceStatus.Sent && i.DueDate >= Today && i.DueDate <= Today.AddDays(7));
        await context.WaitAsync(200);
    }

    /// <summary>Gives a window or page the sample's day, since the machine's clock is months before it.</summary>
    private static void UseSampleToday(object viewModel) =>
        viewModel.GetType().GetField("_today", Any)!.SetValue(viewModel, (Func<DateTime>)(() => Today));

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

    private static async Task OpenOutsideSimplesAsync(ScreenContext context)
    {
        await OpenSettingsAsync(context, scrollTo: "City you issue from");
        var einvoicing = context.Shell.SettingsModalViewModel.EInvoicing;
        einvoicing.SelectedBrazilSimples = einvoicing.BrazilSimplesChoices.Single(c => c.Value == Core.EInvoicing.Settings.BrazilSimplesOption.NotOptant);
        await context.WaitAsync(600);
    }

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        context.ShowAppPage("Customers");
        await context.WaitAsync(800);
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        App.CustomerModalsViewModel!.OpenEditModal(page.Customers.Single(c => c.Id == Agromaquinas));
        App.CustomerModalsViewModel.EInvoicingFields.IsOpen = true;
        await context.WaitAsync(600);
        context.ScrollTo("City (município)");
    }

    private static async Task OpenEditorAsync(ScreenContext context, string draftId, string? scrollTo)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(800);
        var page = Page<InvoicesPageViewModel>("_invoicesPageViewModel");
        var editor = App.InvoiceModalsViewModel!;
        editor.ContinueDraftInvoice(page.Invoices.Single(i => i.Id == draftId));
        // The agency takes card and Pix payments through the payment portal, whose sign-in a window-less run has no way to reach.
        editor.IsPortalReady = true;
        await context.WaitAsync(1500);
        await PaintPaperAsync(context, editor.PreviewHtml, scrollTo);
    }

    /// <summary>Draws the editor's page with Edge, the engine the app's web view uses, where the web view would be, since a window-less run has none.</summary>
    private static async Task PaintPaperAsync(ScreenContext context, string html, string? scrollTo)
    {
        var preview = context.All<InvoicePreviewControl>().First(p => p.Name == "EditorPreview");
        var root = preview.GetVisualDescendants().OfType<Panel>().First(p => p.Name == "RootPanel");
        var width = (int)Math.Round(root.Bounds.Width);
        var height = (int)Math.Round(root.Bounds.Height);
        var background = context.IsDark ? "#1f2937" : "#e5e7eb";
        var page = html.Replace("</head>", $"<style>html,body{{background:{background} !important;}} body{{padding:24px 0 !important;}}</style></head>");
        if (scrollTo != null)
            // Edge's screenshot paints only the top of a scrolled page, so the page is moved up instead, no further than its end.
            page = page.Replace("</body>", "<script>var head = Array.from(document.querySelectorAll('td.h')).find(function (t) { return t.textContent.indexOf('"
                                             + scrollTo + "') >= 0; }); if (head) document.body.style.transform = 'translateY(' + Math.max(16 - head.getBoundingClientRect().top, window.innerHeight - document.documentElement.scrollHeight) + 'px)';</script></body>");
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

    #region NFS-e details, cancelling and replacing

    private static async Task OpenDetailsAsync(ScreenContext context, string id)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        context.Shell.EInvoiceDetailsModalViewModel.Open(Data, Invoice(id));
    }

    private static async Task OpenCancelAsync(ScreenContext context)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        UseSampleToday(window);
        window.Open(Data, Invoice(ToCancel), CorrectionKind.CancelInFull);
        window.ReasonText = "Ensaio fotográfico adiado pela cliente para maio; a nova nota será emitida na data do serviço.";
        await context.WaitAsync(300);
    }

    private static async Task OpenReplaceAsync(ScreenContext context, bool toEnd)
    {
        await ShowInvoicesAsync(context);
        await context.WaitAsync(600);
        var window = context.Shell.EInvoiceCorrectionModalViewModel;
        UseSampleToday(window);
        window.Open(Data, Invoice(ToReplace), CorrectionKind.FixDetails);
        window.Rows[1].Description = "Produção de 12 fotos e 4 vídeos curtos para o cardápio de outono";
        window.ReasonText = "Descrição do serviço incompleta: faltaram a quantidade e o tema das fotos e vídeos entregues.";
        await context.WaitAsync(600);
        if (toEnd)
            context.ScrollToEnd(context.All<EInvoiceCorrectionModal>().First());
    }

    #endregion

    #region Printed DANFSe

    private static async Task PrintAsync(DocumentContext document, string id)
    {
        var invoice = Invoice(id);
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, Data), Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }

    #endregion

    #region Simples Nacional

    private static async Task ShowSimplesAsync(ScreenContext context)
    {
        context.ShowAppPage("SalesTax");
        await context.WaitAsync(300);
        var page = Page<SimplesNacionalPageViewModel>("_simplesNacionalPageViewModel");
        UseSampleToday(page);
        page.Reload();
        await context.WaitAsync(600);
    }

    private static async Task OpenDasAsync(ScreenContext context, bool toEnd)
    {
        await ShowSimplesAsync(context);
        var window = context.Shell.SimplesDasModalViewModel;
        UseSampleToday(window);
        window.Open(Data, 2027, 3);
        await context.WaitAsync(900);
        if (toEnd)
            context.ScrollToEnd(context.All<SimplesDasModal>().First());
    }

    #endregion

    #region Domínio

    private static async Task OpenDominioAsync(ScreenContext context, bool toEnd)
    {
        context.ShowAppPage("Reports");
        await context.WaitAsync(600);
        var window = context.Shell.DominioExportModalViewModel;
        UseSampleToday(window);
        window.Open();
        await context.WaitAsync(900);
        if (toEnd)
            context.ScrollToEnd(context.All<DominioExportModal>().First());
    }

    #endregion
}
