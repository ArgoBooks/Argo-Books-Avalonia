using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>The number a Peruvian or Chilean document takes next: the next of its Nubefact series, or the next folio of its type's CAF.</summary>
public static class PeruChileNumbers
{
    /// <summary>The number an invoice would take, or null outside Peru and Chile or when no series or folios are set up for it.</summary>
    public static string? ForInvoice(CompanyData data, Invoice? invoice, DateTime today) => EInvoiceCountries.Of(data) switch
    {
        EInvoiceCountry.Peru => Peru(data, invoice?.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura, null, invoice?.EInvoiceDetails?.Peru?.Serie),
        EInvoiceCountry.Chile => Chile(data, invoice?.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura, today),
        _ => null
    };

    /// <summary>The number a credit or debit note on <paramref name="original"/> would take.</summary>
    public static string? ForNote(CompanyData data, Invoice original, CorrectionNote note, DateTime today)
    {
        var credit = note.Kind == DocumentKind.CreditNote;
        return EInvoiceCountries.Of(data) switch
        {
            EInvoiceCountry.Peru => Peru(data, credit ? PeruDocumentType.CreditNote : PeruDocumentType.DebitNote,
                original.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura, null),
            EInvoiceCountry.Chile => Chile(data, credit ? DteTypes.CreditNote : DteTypes.DebitNote, today),
            _ => null
        };
    }

    private static string? Peru(CompanyData data, PeruDocumentType type, PeruDocumentType? modifies, string? serie)
    {
        var series = data.Settings.EInvoicing?.Peru?.Series.Where(s => s.Type == type
            && (modifies == null || (s.Modifies ?? PeruDocumentType.Factura) == modifies)).ToList() ?? [];
        var chosen = series.FirstOrDefault(s => s.Serie == serie) ?? series.FirstOrDefault();
        return chosen == null ? null : PeruDocuments.Number(chosen.Serie, chosen.NextNumber);
    }

    private static string? Chile(CompanyData data, int type, DateTime today) =>
        data.Settings.EInvoicing?.Chile is { } settings && ChileModule.NextCaf(settings, type, today) is { } caf
            ? DteTypes.Number(type, Math.Max(caf.NextFolio, caf.From))
            : null;
}
