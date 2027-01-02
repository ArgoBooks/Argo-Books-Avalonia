using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.Models.Invoices;
using static ArgoBooks.PeClScreens.AppWindows;
using static ArgoBooks.PeClScreens.SampleChile;

namespace ArgoBooks.PeClScreens;

/// <summary>The Chile half of the design's screens, drawn by the app's own pages and windows for the consultancy in Providencia on 20 January 2027.</summary>
internal static class ChileScreens
{
    public static void Register(ScreenList list)
    {
        list.Add("11-chile-settings", "Settings, E-invoicing: connected to the business's own SimpleAPI account, with the RUT, razón social and giro", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await OpenSettingsAsync(context, null);
        });
        list.Add("11b-chile-settings-company", "Settings, E-invoicing: the Actecos, SII office and the resolution that authorises the business", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await OpenSettingsAsync(context, "Line of business (giro)");
        });
        list.Add("11c-chile-settings-simpleapi", "Settings, E-invoicing: the SimpleAPI key, the signer's certificate and the folios left",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenSettingsAsync(context, "SimpleAPI");
            });

        list.Add("12-chile-folios", "Folios window: each CAF loaded, what is left of it and when it expires", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await OpenSettingsAsync(context, "SimpleAPI");
            context.Shell.ChileFoliosModalViewModel.Open();
            await context.WaitAsync(300);
        });

        list.Add("13-chile-customer", "Customer window: Constructora Los Andes Sur with its giro and comuna", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await OpenCustomerAsync(context, AndesId, "Company");
        });

        list.Add("14-chile-factura-editor", "Invoice editor: a factura for the winery on credit, citing its purchase order, with the folio it takes",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenEditorAsync(context, Draft, "Document type");
            });

        list.Add("15-chile-invoices-page", "Invoices page with each DTE's SII status and the buyer's eight days", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await ShowInvoicesAsync(context);
        });

        list.Add("16-chile-factura-accepted", "DTE details: factura FE 1248, accepted by the SII, with the buyer's eight days running",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenDetailsAsync(context, Main);
            });
        list.Add("16b-chile-claimed-by-buyer", "DTE details: FE 1241, which the buyer claimed in the SII's registry",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenDetailsAsync(context, Claimed);
            });
        list.Add("16c-chile-accepted-with-reparos", "DTE details: FE 1244, accepted by the SII with a reparo",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenDetailsAsync(context, Reparos);
            });
        list.Add("16d-chile-accepted-by-buyer", "DTE details: FE 1246, which the buyer accepted in the SII's registry",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Santiago, Now);
                await OpenDetailsAsync(context, VinaLicence);
            });

        list.Add("17-chile-credit-note-reason", "Nota de crédito cancelling FE 1241 after the buyer's claim, with its CodRef", async context =>
        {
            await UseAsync(context, SampleBusiness.Santiago, Now);
            await OpenCorrectionAsync(context, Claimed, CorrectionKind.CancelInFull, window =>
                window.ReasonText = "Reclamo del receptor: el levantamiento se postergó a marzo", scrollTo: "Reason, printed on the document");
        });

        list.AddDocument("18-chile-factura-printed", "Printed factura FE 1248 with its timbre, and the cedible copy with the acuse de recibo",
            async document => await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return ChileanDtePdf.Render(ChileanPrintout.For(CurrentData, Invoice(Main)));
            })));
        list.AddDocument("18b-chile-factura-exenta-printed", "Printed factura exenta FEX 12 for the office sublet", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return ChileanDtePdf.Render(ChileanPrintout.For(CurrentData, Invoice(Exempt)), withCedible: false);
            })));
        list.AddDocument("18c-chile-boleta-printed", "Printed boleta BE 312 for a workshop place", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return ChileanDtePdf.Render(ChileanPrintout.For(CurrentData, Invoice(Boleta)));
            })));
        list.AddDocument("18d-chile-credit-note-printed", "Printed nota de crédito NC 58, which cancels FE 1241", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return ChileanDtePdf.Render(ChileanPrintout.ForNote(CurrentData, CancelNote(CurrentData), Invoice(Claimed)));
            })));
    }
}
