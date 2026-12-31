using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Which earlier CFDIs a new one relates to: the invoice a credit or debit note corrects, or the CFDI a replacement replaces.</summary>
public static class CfdiRelations
{
    /// <summary>c_TipoRelacion 01: Nota de crédito de los documentos relacionados.</summary>
    public const string CreditNote = "01";

    /// <summary>c_TipoRelacion 02: Nota de débito de los documentos relacionados.</summary>
    public const string DebitNote = "02";

    /// <summary>c_TipoRelacion 04: Sustitución de los CFDI previos.</summary>
    public const string Replaces = "04";

    /// <summary>The CfdiRelacionados node of a new CFDI: none for a plain invoice, and the related CFDI's folio fiscal when the SAT knows it.</summary>
    public static IReadOnlyList<CfdiRelation> For(CompanyData data, EInvoiceDocument document)
    {
        var (relationship, related) = Related(data, document);
        return relationship != null && related?.EInvoice?.Ids.Uuid is { Length: > 0 } uuid ? [new CfdiRelation(relationship, [uuid])] : [];
    }

    /// <summary>The c_TipoRelacion code and the invoice whose CFDI the document relates to, or nulls for a document that relates to none.</summary>
    internal static (string? Relationship, Invoice? Related) Related(CompanyData data, EInvoiceDocument document) =>
        MexicoDocuments.KindOf(data, document) switch
        {
            CfdiKind.CreditNote => (CreditNote, Corrected(data, document)),
            CfdiKind.DebitNote => (DebitNote, Corrected(data, document)),
            CfdiKind.Invoice when Replaced(data, document) is { } replaced => (Replaces, replaced),
            _ => (null, null)
        };

    /// <summary>The invoice a credit or debit note corrects.</summary>
    private static Invoice? Corrected(CompanyData data, EInvoiceDocument document) =>
        MexicoDocuments.NoteOf(data, document) is { } note ? data.GetInvoice(note.InvoiceId) : null;

    /// <summary>The invoice whose CFDI a replacement takes the place of, which the corrective window drafted the replacement from.</summary>
    internal static Invoice? Replaced(CompanyData data, EInvoiceDocument document)
    {
        var invoice = data.Invoices.FirstOrDefault(i => i.EInvoiceDetails?.PrecedingInvoiceId != null
                                                        && EInvoiceBuilder.CleanNumber(i.InvoiceNumber) == document.Number);
        return invoice == null ? null : data.GetInvoice(invoice.EInvoiceDetails!.PrecedingInvoiceId!);
    }
}
