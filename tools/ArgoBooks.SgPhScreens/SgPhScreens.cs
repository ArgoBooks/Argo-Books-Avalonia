using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.VisualTree;
using static ArgoBooks.SgPhScreens.SampleData;

namespace ArgoBooks.SgPhScreens;

/// <summary>The Singapore and Philippines design's screens, drawn by the app's own pages and windows on 1 January 2027.</summary>
internal static class SgPhScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    private static readonly DateTime Today = new(2027, 1, 1);

    // The moment the studio's printouts say they were made, the morning after the last December entry.
    private static readonly DateTime PrintedAt = new(2027, 1, 1, 9, 14, 0);

    public static void Register(ScreenList list)
    {
        list.Add("01-sales-tax-gst-quarters", "Sales Tax page for the café: GST quarters, the third quarter filed and needing a GST F7", ShowQuartersAsync);
        list.Add("02-gst-f5-october-to-december", "GST F5 for October to December 2026, with the due date and GIRO deduction", context => OpenFormAsync(context, new DateTime(2026, 10, 1), toEnd: false));
        list.Add("03-gst-f5-end", "GST F5, scrolled to the last boxes, what InvoiceNow sent IRAS and the notes", context => OpenFormAsync(context, new DateTime(2026, 10, 1), toEnd: true));
        list.AddDocument("04-gst-f5-printed", "GST F5 for October to December 2026 as saved to PDF", PrintF5Async);
        list.Add("05-gst-f7-july-to-september", "GST F7 correcting the July to September return after a late fit-out bill", context => OpenFormAsync(context, new DateTime(2026, 7, 1), toEnd: false));
        list.Add("06-gst-f7-end", "GST F7, scrolled to the corrected net GST and how to file it", context => OpenFormAsync(context, new DateTime(2026, 7, 1), toEnd: true));
        list.Add("07-due-dates-gst", "Due dates window for the café with the GST F5 and its GIRO day", context => OpenDueDatesAsync(context, SampleBusiness.Cafe));
        list.Add("08-invoicenow-settings", "Settings, E-invoicing: InvoiceNow through the café's own access point", context => OpenSettingsAsync(context, toEnd: false));
        list.Add("09-invoicenow-settings-iras", "Settings, E-invoicing: scrolled to the GST InvoiceNow Requirement and the data sent to IRAS", context => OpenSettingsAsync(context, toEnd: true));
        list.Add("10-invoices-invoicenow-column", "Invoices page for the café with the InvoiceNow column", context => ShowPageAsync(context, SampleBusiness.Cafe, "Invoices"));
        list.Add("11-invoicenow-details", "InvoiceNow details of catering invoice INV-2026-0035, delivered and sent to IRAS", OpenDetailsAsync);
        list.Add("12-customer-peppol-id", "Customer window: Tiong Bahru Design Studio's Peppol ID from its UEN", context => OpenCustomerAsync(context, SampleBusiness.Cafe, DesignStudioId, showEInvoicing: true));

        list.Add("13-sales-tax-bir-banner", "Sales Tax page for the studio with the BIR books and CAS banner", context => ShowSalesTaxAsync(context, SampleBusiness.Studio));
        list.Add("14-bir-registration-to-apply", "BIR books and CAS window before the certificate: the papers to send through ORUS", OpenUnregisteredAsync);
        list.Add("15-bir-registration-registered", "BIR books and CAS window once registered, with the notice of the withholding line change to send", context => OpenBirAsync(context, 0));
        list.Add("16-bir-books-december", "BIR books for December 2026, each ready to print or save", context => OpenBirAsync(context, 1));
        list.Add("17-bir-audit-trail", "BIR audit trail for December 2026: who added, changed and voided what", context => OpenBirAsync(context, 2));
        list.Add("18-bir-reports", "BIR reports: the quarter's summary list of sales opened out, purchases, tax withheld and voided invoices", context => OpenBirAsync(context, 3, openSummary: true));
        list.Add("19-due-dates-bir", "Due dates window for the studio with the summary lists and the books to register", context => OpenDueDatesAsync(context, SampleBusiness.Studio));
        list.Add("20-customer-withholds-tax", "Customer window: Bantayan Land Corporation withholds 2% from what it pays", context => OpenCustomerAsync(context, SampleBusiness.Studio, "CUS-001"));

        list.AddDocument("21-service-invoice-si-000147", "Printed service invoice SI-000147 with the VAT breakdown, withholding line and CAS details", PrintServiceInvoiceAsync);
        list.AddDocument("22-general-journal-december", "General journal for December 2026", document => PrintBookAsync(document, BirBook.GeneralJournal));
        list.AddDocument("23-general-ledger-december", "General ledger for December 2026", document => PrintBookAsync(document, BirBook.GeneralLedger));
        list.AddDocument("24-sales-journal-december", "Sales journal for December 2026", document => PrintBookAsync(document, BirBook.SalesJournal));
        list.AddDocument("25-purchase-journal-december", "Purchase journal for December 2026", document => PrintBookAsync(document, BirBook.PurchaseJournal));
        list.AddDocument("26-cash-receipts-journal-december", "Cash receipts journal for December 2026", document => PrintBookAsync(document, BirBook.CashReceiptsJournal));
        list.AddDocument("27-cash-disbursements-journal-december", "Cash disbursements journal for December 2026", document => PrintBookAsync(document, BirBook.CashDisbursementsJournal));
        list.AddDocument("28-audit-trail-printout", "Audit trail printout for December 2026", PrintAuditTrailAsync);
        list.AddDocument("29-system-description", "Summary of system description for the CAS application, printed before the certificate", document =>
            PrintPaperAsync(document, header => BirPapers.SystemDescription(Data, header with { AcLine = null })));
        list.AddDocument("30-notice-of-system-change", "Notice to the RDO of the withholding line added to invoices", document => PrintPaperAsync(document,
            header => BirPapers.ChangeNotice(Data, header, Data.Settings.Company.Philippines!.Cas!.ChangeNotices[0], Today)));
    }

    /// <summary>The running session, which documents use to pick the business they print for.</summary>
    public static AppSession Session { get; set; } = null!;

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    private static Invoice Invoice(string number) => Data.Invoices.Single(i => i.InvoiceNumber == number);

    private static async Task ShowPageAsync(ScreenContext context, SampleBusiness business, string page)
    {
        context.Use(business);
        context.ShowAppPage(page);
        // The page reads the plan when it is first made, before the sample business is switched to Premium.
        if (page == "Invoices")
            Page<InvoicesPageViewModel>("_invoicesPageViewModel").HasPremium = true;
        await context.WaitAsync(800);
    }

    #region Singapore

    private static Task ShowSalesTaxAsync(ScreenContext context, SampleBusiness business) => ShowPageAsync(context, business, "SalesTax");

    /// <summary>The Sales Tax page with the note on the filed quarter open, as when the pointer rests on it.</summary>
    private static async Task ShowQuartersAsync(ScreenContext context)
    {
        await ShowSalesTaxAsync(context, SampleBusiness.Cafe);
        var changed = context.Text("Changed since filed").FindAncestorOfType<Grid>()!;
        ToolTip.SetPlacement(changed, PlacementMode.BottomEdgeAlignedLeft);
        ToolTip.SetIsOpen(changed, true);
        context.OnDone(() => ToolTip.SetIsOpen(changed, false));
    }

    private static SalesTaxPeriodRow Quarter(DateTime start) =>
        Page<SalesTaxPageViewModel>("_salesTaxPageViewModel").Periods.Single(r => r.Period.Start == start);

    private static async Task OpenFormAsync(ScreenContext context, DateTime start, bool toEnd)
    {
        await ShowSalesTaxAsync(context, SampleBusiness.Cafe);
        Page<SalesTaxPageViewModel>("_salesTaxPageViewModel").SeeFormCommand.Execute(Quarter(start));
        await context.WaitAsync(900);
        var modal = context.All<ArgoBooks.Modals.SalesTaxFormModal>().First();
        if (toEnd)
            context.ScrollToEnd(modal);
    }

    private static async Task PrintF5Async(DocumentContext document)
    {
        Session.Use(SampleBusiness.Cafe);
        Session.ShowAppPage("SalesTax");
        await Task.Delay(800);
        var form = App.SalesTaxModalsViewModel!.FormModal;
        Page<SalesTaxPageViewModel>("_salesTaxPageViewModel").SeeFormCommand.Execute(Quarter(new DateTime(2026, 10, 1)));
        var calculated = typeof(SalesTaxFormModalViewModel).GetField("_form", Any)!.GetValue(form)!;
        var print = (SalesTaxFormPrint)typeof(SalesTaxFormModalViewModel).GetMethod("Print", Any)!.Invoke(form, [Data.Settings.Company.Name!, calculated])!;
        form.IsOpen = false;
        await document.SavePdfAsync(SalesTaxFormPdfRenderer.Render(print));
    }

    private static async Task OpenDueDatesAsync(ScreenContext context, SampleBusiness business)
    {
        await ShowPageAsync(context, business, "SalesTax");
        context.Shell.DueDatesModalViewModel.Open();
        context.Shell.DueDatesModalViewModel.SpanIndex = 3;
        await context.WaitAsync(900);
    }

    private static async Task OpenSettingsAsync(ScreenContext context, bool toEnd)
    {
        context.Use(SampleBusiness.Cafe);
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
            context.ScrollTo("GST InvoiceNow Requirement");
    }

    private static async Task OpenDetailsAsync(ScreenContext context)
    {
        await ShowPageAsync(context, SampleBusiness.Cafe, "Invoices");
        context.Shell.EInvoiceDetailsModalViewModel.Open(Data, Invoice(CateringInvoice));
    }

    private static async Task OpenCustomerAsync(ScreenContext context, SampleBusiness business, string customerId, bool showEInvoicing = false)
    {
        await ShowPageAsync(context, business, "Customers");
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        // The page keeps the list it loaded for the other business until it is told to load again.
        typeof(CustomersPageViewModel).GetMethod("LoadCustomers", Any)!.Invoke(page, null);
        var modal = App.CustomerModalsViewModel!;
        modal.OpenEditModal(page.Customers.Single(c => c.Id == customerId));
        if (!showEInvoicing)
            return;
        modal.EInvoicingFields.IsOpen = true;
        context.OnDone(() => modal.EInvoicingFields.IsOpen = false);
        await context.WaitAsync(600);
        context.ScrollTo("Tax number (VAT, GST or similar)", 100);
    }

    #endregion

    #region Philippines

    private static BirCasModalViewModel Bir => App.SalesTaxModalsViewModel!.Bir;

    private static async Task OpenBirAsync(ScreenContext context, int tab, bool openSummary = false)
    {
        await ShowSalesTaxAsync(context, SampleBusiness.Studio);
        Bir.AsOf = Today;
        Bir.Open(tab);
        if (openSummary)
        {
            Bir.ToggleSummaryCommand.Execute(null);
            context.OnDone(() => Bir.ToggleSummaryCommand.Execute(null));
        }
        await context.WaitAsync(900);
    }

    private static async Task OpenUnregisteredAsync(ScreenContext context)
    {
        context.Use(SampleBusiness.Studio);
        var cas = Data.Settings.Company.Philippines!.Cas!;
        var (ac, issued, notices) = (cas.AcNumber, cas.AcIssuedOn, cas.ChangeNotices.ToList());
        cas.AcNumber = null;
        cas.AcIssuedOn = null;
        cas.ChangeNotices.Clear();
        context.OnDone(() =>
        {
            cas.AcNumber = ac;
            cas.AcIssuedOn = issued;
            cas.ChangeNotices.AddRange(notices);
        });
        await OpenBirAsync(context, 0);
    }

    private static BirHeader Header => BirHeader.For(Data, Bookkeeper, PrintedAt, AppInfo.VersionNumber);

    private static (DateTime From, DateTime To) December => (new DateTime(2026, 12, 1), new DateTime(2026, 12, 31));

    private static async Task PrintBookAsync(DocumentContext document, BirBook book)
    {
        Session.Use(SampleBusiness.Studio);
        var books = new BirBooks(Data, December.From, December.To);
        await document.SavePdfAsync(BirDocuments.Pdf(BirDocuments.Sheet(books, book), Header));
    }

    private static async Task PrintAuditTrailAsync(DocumentContext document)
    {
        Session.Use(SampleBusiness.Studio);
        await document.SavePdfAsync(BirDocuments.Pdf(BirDocuments.AuditTrail(Data, December.From, December.To, Bookkeeper), Header));
    }

    private static async Task PrintPaperAsync(DocumentContext document, Func<BirHeader, byte[]> make)
    {
        Session.Use(SampleBusiness.Studio);
        await document.SavePdfAsync(make(Header));
    }

    private static async Task PrintServiceInvoiceAsync(DocumentContext document)
    {
        Session.Use(SampleBusiness.Studio);
        var invoice = Invoice(PrintedInvoice);
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared)
            .RenderInvoice(invoice, InvoiceTemplateFactory.TemplateOf(invoice, Data), Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }

    #endregion
}
