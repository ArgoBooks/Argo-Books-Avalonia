using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.PurchaseOrders;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;
using static ArgoBooks.MadeWithScreens.SampleStudio;

namespace ArgoBooks.MadeWithScreens;

/// <summary>The design's documents with and without the line, the invoice email a customer gets, and the upgrade window that lists the line's removal.</summary>
internal static class MadeWithScreens
{
    private static CompanyData Data => App.CompanyManager!.CompanyData!;

    private static InvoiceHtmlRenderer Renderer => new(SalesTaxRulesService.Shared);

    public static void Register(ScreenList list)
    {
        list.AddDocument("01-free-plan-invoice-with-the-line", "Invoice on the free plan, printed to PDF", document =>
            document.SavePrintedPageAsync(Renderer.RenderInvoice(Invoice(Data), Template(Data, InvoiceTemplateType.Professional), Data, freePlanLine: true)));
        list.AddDocument("02-premium-invoice-without-the-line", "The same invoice on Premium", document =>
            document.SavePrintedPageAsync(Renderer.RenderInvoice(Invoice(Data), Template(Data, InvoiceTemplateType.Professional), Data, freePlanLine: false)));
        list.AddDocument("03-free-plan-full-page-invoice-line-in-the-margin", "An invoice that fills its page, with the line moved into the bottom margin", document =>
            document.SavePrintedPageAsync(Renderer.RenderInvoice(FullPageInvoice(Data), Template(Data, InvoiceTemplateType.Professional), Data, freePlanLine: true)));
        list.AddDocument("04-free-plan-quote-with-the-line", "Quote on the free plan, printed to PDF", document =>
            document.SavePrintedPageAsync(Renderer.RenderQuote(Quote(Data), Template(Data, InvoiceTemplateType.Professional), Data, freePlanLine: true)));
        list.AddDocument("05-free-plan-sales-receipt-with-the-line", "Sales receipt on the free plan, printed to PDF", document =>
            document.SavePrintedPageAsync(Renderer.RenderInvoice(Receipt(Data), Template(Data, InvoiceTemplateType.Ribbon), Data, freePlanLine: true)));
        list.AddDocument("06-free-plan-purchase-order-with-the-line", "Purchase order on the free plan", document =>
            document.SavePdfAsync(PurchaseOrderPdfRenderer.Render(Order(Data), Data, freePlanLine: true, SalesTaxRulesService.Shared)));
        list.AddDocument("07-free-plan-invoice-email-with-the-line", "The email the customer gets with a free-plan invoice", document =>
            document.SavePagePictureAsync(InvoiceEmail.Html(Invoice(Data), CompanyName, "Priya Raman"), 720, 672));

        list.Add("08-upgrade-window-premium-benefits", "Upgrade window on the free plan, with the line's removal among Premium's benefits", OpenUpgrade);
    }

    /// <summary>Opens the upgrade window as a free-plan owner in Canada sees it, with the plans the website sends once its plan list names the line.</summary>
    private static async Task OpenUpgrade(ScreenContext context)
    {
        var upgrade = context.Shell.UpgradeModalViewModel;
        var apply = typeof(UpgradeModalViewModel).GetMethod("ApplyPlansJson", BindingFlags.NonPublic | BindingFlags.Instance)!;
        upgrade.CompanyCountry = "Canada";
        apply.Invoke(upgrade, [PlansResponse.Json]);
        upgrade.IsOpen = true;
        context.OnDone(() => upgrade.IsOpen = false);
        // The app fetches the live plans once at start, and this keeps that answer from replacing the design's if it arrives late.
        await context.WaitAsync(600);
        apply.Invoke(upgrade, [PlansResponse.Json]);
    }
}
