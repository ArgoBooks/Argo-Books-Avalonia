using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;
using static ArgoBooks.SgPhScreens.SampleData;

namespace ArgoBooks.SgPhScreens;

/// <summary>The studio's voids, its customers' tax codes and 2307s, and its seller's details on every invoice layout, drawn on 1 January 2027.</summary>
internal static class BirVoidScreens
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    public static void Register(ScreenList list)
    {
        list.Add("31-bir-void-electricity-bill", "Void window for the December electricity bill keyed from the meter estimate, ready to void and enter again", VoidBillAsync);
        list.Add("32a-bir-2307-matching", "BIR reports: the 2307s the studio's customers sent, matched against the tax withheld in its books", context => OpenReportsAsync(context, certificates: true));
        list.Add("32b-bir-2307-record", "Recording the 2307 Luzon Digital Bank sends for the fourth quarter, filled in from the books", RecordCertificateAsync);
        list.Add("32c-bir-void-report", "BIR reports: the void report listing SI-000146 and the December electricity bill", context => OpenReportsAsync(context, certificates: false));
        list.Add("33-customer-withholding-atc", "Customer window: Bantayan Land Corporation withholds 2% under WC160", OpenCustomerAsync);
        list.AddDocument("34a-service-invoice-professional", "Printed service invoice SI-000147 on the Professional layout, with the seller's details at the top",
            document => PrintOnAsync(document, InvoiceTemplateType.Professional));
        list.AddDocument("34b-service-invoice-modern", "Printed service invoice SI-000147 on the Modern layout, with the seller's details at the top",
            document => PrintOnAsync(document, InvoiceTemplateType.Modern));
    }

    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static T Page<T>(string field) => (T)typeof(App).GetField(field, Any)!.GetValue(null)!;

    private static BirCasModalViewModel Bir => App.SalesTaxModalsViewModel!.Bir;

    private static async Task VoidBillAsync(ScreenContext context)
    {
        context.Use(SampleBusiness.Studio);
        context.ShowAppPage(PageNames.Expenses);
        var page = Page<ExpensesPageViewModel>("_expensesPageViewModel");
        // The page keeps the list it loaded for the other business until it is told to load again.
        typeof(ExpensesPageViewModel).GetMethod("LoadExpenses", Any)!.Invoke(page, null);
        await context.WaitAsync(800);

        var settings = App.SettingsService!.GlobalSettings;
        var signedAs = settings.BirUserName;
        settings.BirUserName = Owner;
        var estimate = Data.Settings.Company.Philippines!.Voids.Single(v => v.Kind == BirVoidKind.Purchase).Purchase!;
        var window = App.SalesTaxModalsViewModel!.BirVoid;
        window.Open(estimate, enterAgain: true);
        window.Reason = "Keyed from the meter estimate. Entered again from the bill.";
        context.OnDone(() =>
        {
            window.CloseCommand.Execute(null);
            settings.BirUserName = signedAs;
        });
        await context.WaitAsync(700);
    }

    private static async Task OpenBirReportsAsync(ScreenContext context)
    {
        context.Use(SampleBusiness.Studio);
        context.ShowAppPage(PageNames.SalesTax);
        await context.WaitAsync(800);
        Bir.AsOf = new DateTime(2027, 1, 1);
        Bir.Open(3);
    }

    private static async Task OpenReportsAsync(ScreenContext context, bool certificates)
    {
        await OpenBirReportsAsync(context);
        var toggle = certificates ? Bir.Toggle2307Command : Bir.ToggleVoidReportCommand;
        toggle.Execute(null);
        context.OnDone(() => toggle.Execute(null));
        await context.WaitAsync(900);
        context.ScrollTo(certificates ? Bir.CertificatesTitle : Bir.VoidReportTitle, 120);
        await context.WaitAsync(300);
    }

    private static async Task RecordCertificateAsync(ScreenContext context)
    {
        await OpenBirReportsAsync(context);
        Bir.Toggle2307Command.Execute(null);
        Bir.NewCertificateCommand.Execute(null);
        context.OnDone(() =>
        {
            Bir.CancelCertificateCommand.Execute(null);
            Bir.Toggle2307Command.Execute(null);
        });
        await context.WaitAsync(900);
        context.ScrollTo(Bir.CertificateFormTitle, 60);
        await context.WaitAsync(300);
    }

    private static async Task OpenCustomerAsync(ScreenContext context)
    {
        context.Use(SampleBusiness.Studio);
        context.ShowAppPage(PageNames.Customers);
        var page = Page<CustomersPageViewModel>("_customersPageViewModel");
        typeof(CustomersPageViewModel).GetMethod("LoadCustomers", Any)!.Invoke(page, null);
        await context.WaitAsync(800);
        App.CustomerModalsViewModel!.OpenEditModal(page.Customers.Single(c => c.Id == "CUS-001"));
        await context.WaitAsync(600);
        context.ScrollTo("Tax number (VAT, GST or similar)", 100);
        await context.WaitAsync(300);
    }

    private static async Task PrintOnAsync(DocumentContext document, InvoiceTemplateType layout)
    {
        SgPhScreens.Session.Use(SampleBusiness.Studio);
        var invoice = Data.Invoices.Single(i => i.InvoiceNumber == PrintedInvoice);
        var template = Data.InvoiceTemplates.First(t => t.BaseTemplate == layout);
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared).RenderInvoice(invoice, template, Data, CurrencyInfo.GetSymbol(invoice.OriginalCurrency));
        await document.SavePrintedPageAsync(html);
    }
}
