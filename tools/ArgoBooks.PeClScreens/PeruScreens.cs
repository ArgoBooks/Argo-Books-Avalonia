using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Models.Invoices;
using static ArgoBooks.PeClScreens.AppWindows;
using static ArgoBooks.PeClScreens.SamplePeru;

namespace ArgoBooks.PeClScreens;

/// <summary>The Peru half of the design's screens, drawn by the app's own pages and windows for the restaurant in Miraflores on 20 January 2027.</summary>
internal static class PeruScreens
{
    public static void Register(ScreenList list)
    {
        list.Add("01-peru-settings", "Settings, E-invoicing: connected to the business's own Nubefact account, with the RUC, regime and the 15% rate for small restaurants",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenSettingsAsync(context, null);
            });
        list.Add("01b-peru-settings-nubefact", "Settings, E-invoicing: the Nubefact ruta and token, and the series with their next numbers",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenSettingsAsync(context, "Nubefact");
            });
        list.Add("01c-peru-settings-ose", "Settings, E-invoicing: emailing, the 80 mm ticket for boletas and the OSE registration with SUNAT",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenSettingsAsync(context, "Nubefact emails each comprobante to the customer");
            });

        list.Add("02-peru-customer", "Customer window: Consultora Andina with its RUC", async context =>
        {
            await UseAsync(context, SampleBusiness.Lima, Now);
            await OpenCustomerAsync(context, AndinaId, "Company");
        });

        list.Add("03-peru-boleta-editor", "Invoice editor: a boleta for a birthday dinner over S/ 700, which names the diner by DNI",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenEditorAsync(context, BoletaDraft, "COMPROBANTE");
            });
        list.Add("03b-peru-factura-on-credit", "Invoice editor: a factura for the Costa Verde's event on 30 days' credit, in one cuota",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenEditorAsync(context, FacturaDraft, "COMPROBANTE");
            });

        list.Add("04-peru-invoices-page", "Invoices page with each comprobante's SUNAT status", async context =>
        {
            await UseAsync(context, SampleBusiness.Lima, Now);
            await ShowInvoicesAsync(context);
        });

        list.Add("05-peru-factura-accepted", "Comprobante details: factura F001-482, accepted by SUNAT, with its QR code",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenDetailsAsync(context, Accepted);
            });
        list.Add("05b-peru-boleta-daily-summary", "Comprobante details: boleta B001-3917, issued and waiting for the daily summary",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenDetailsAsync(context, InSummary);
            });
        list.Add("05c-peru-accepted-with-observation", "Comprobante details: F001-479, accepted with an observation",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenDetailsAsync(context, Observed);
            });
        list.Add("05d-peru-rejected-0154", "Comprobante details: F001-475, rejected because Nubefact wasn't yet registered as the OSE",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, new DateTime(2027, 1, 2, 12, 50, 0));
                await OpenDetailsAsync(context, Rejected);
            });

        list.Add("06-peru-void-with-baja", "Voiding F001-482 with a comunicación de baja, with the reason and SUNAT's deadline",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenDetailsAsync(context, Accepted, window =>
                {
                    window.OpenBajaPanel(window.Record!);
                    window.BajaReason = "Emitida por error: el almuerzo se facturará con el evento del viernes";
                }, scrollTo: "Void with a comunicación de baja");
            });
        list.Add("06b-peru-voided", "Comprobante details: F001-481, voided with a baja SUNAT accepted",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenDetailsAsync(context, Voided);
            });

        list.Add("07-peru-credit-note-reason", "Nota de crédito on F001-479: two pisco sours taken off, with SUNAT's reason code",
            async context =>
            {
                await UseAsync(context, SampleBusiness.Lima, Now);
                await OpenCorrectionAsync(context, Observed, CorrectionKind.CreditPart, window =>
                {
                    window.Rows[1].QuantityText = "4";
                    window.ReasonText = "Dos pisco sour eran de cortesía y se cobraron por error";
                }, scrollTo: "Reason, printed on the document");
            });

        list.AddDocument("08-peru-factura-printed", "Printed factura F001-482, A4, with the cuota, the QR code and the hash", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return PeruvianInvoicePdf.Render(PeruvianPrintout.For(CurrentData, Invoice(Accepted)), ticket: false);
            })));
        list.AddDocument("09-peru-boleta-ticket", "Printed boleta B001-3917 as an 80 mm ticket", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                return PeruvianInvoicePdf.Render(PeruvianPrintout.For(CurrentData, Invoice(InSummary)), ticket: true);
            })));
        list.AddDocument("10-peru-credit-note-printed", "Printed nota de crédito FC01-23, which takes four menús off F001-478", async document =>
            await document.SavePdfAsync(await OnUiAsync(() =>
            {
                Apply(CurrentData);
                var note = CurrentData.CorrectionNotes!.Single(n => n.Id == CreditNote);
                return PeruvianInvoicePdf.Render(PeruvianPrintout.ForNote(CurrentData, note, Invoice(CostaVerde)), ticket: false);
            })));
    }
}
