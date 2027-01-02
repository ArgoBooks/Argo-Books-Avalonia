using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>
/// The legal printed copy of a Peruvian comprobante or a Chilean DTE, in Spanish whatever the app's language, which Print and Save PDF
/// give in place of the app's own template once the document is issued.
/// </summary>
public static class PeruChilePrint
{
    /// <summary>The printed comprobante or DTE, or null for an invoice the provider hasn't answered for yet, or one SUNAT or the SII rejected.</summary>
    public static byte[]? ForInvoice(CompanyData data, Invoice invoice)
    {
        if (!Printable(invoice.EInvoice))
            return null;
        if (invoice.EInvoice!.Peru is { } peru)
            return PeruvianInvoicePdf.Render(PeruvianPrintout.For(data, invoice), Ticket(data, peru.Type));
        if (invoice.EInvoice.Chile is { } chile)
            return ChileanDtePdf.Render(ChileanPrintout.For(data, invoice), withCedible: DteTypes.HasCedibleCopy(chile.DteType));
        return null;
    }

    /// <summary>The printed nota de crédito or débito, or null when it isn't issued as one.</summary>
    public static byte[]? ForNote(CompanyData data, CorrectionNote note, Invoice original)
    {
        if (!Printable(note.EInvoice))
            return null;
        if (note.EInvoice!.Peru != null)
            return PeruvianInvoicePdf.Render(PeruvianPrintout.ForNote(data, note, original), ticket: false);
        if (note.EInvoice.Chile != null)
            return ChileanDtePdf.Render(ChileanPrintout.ForNote(data, note, original), withCedible: false);
        return null;
    }

    // A boleta prints as the 80 mm ticket when the business chose it; facturas and notes always print on A4.
    private static bool Ticket(CompanyData data, PeruDocumentType type) =>
        type == PeruDocumentType.Boleta && data.Settings.EInvoicing?.Peru?.BoletaTicket == true;

    // The copy carries Nubefact's hash and QR text, or the DTE's timbre, so it prints only once the provider has given them.
    private static bool Printable(EInvoiceRecord? record) =>
        record is { Status: not (EInvoiceStatus.Rejected or EInvoiceStatus.NotNeeded) }
        && (record.Peru is { Hash: not null } || record.Chile is { Timbre.Length: > 0 });
}
