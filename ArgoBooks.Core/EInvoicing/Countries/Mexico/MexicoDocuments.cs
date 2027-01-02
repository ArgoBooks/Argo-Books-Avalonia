using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>What a Mexican document is for Facturapi and the SAT.</summary>
public enum CfdiKind
{
    /// <summary>A CFDI de ingreso for a sale, including a replacement that relates to the CFDI it replaces with 04.</summary>
    Invoice,

    /// <summary>A CFDI de egreso that takes part of an invoice back, related with 01.</summary>
    CreditNote,

    /// <summary>A CFDI de ingreso that charges more on an invoice, related with 02.</summary>
    DebitNote,

    /// <summary>Not a CFDI: the request that asks the SAT to cancel the invoice with a motive.</summary>
    Cancellation,

    /// <summary>A CFDI de pago (complemento de pago 2.0) for a payment on an invoice paid later.</summary>
    PaymentComplement
}

/// <summary>CFDIs a new one relates to, with the SAT's c_TipoRelacion code, such as 01 for a credit note or 04 for a replacement.</summary>
public sealed record CfdiRelation(string Relationship, IReadOnlyList<string> Uuids);

/// <summary>Works out which Mexican document the issuer or the outbox is handling.</summary>
public static class MexicoDocuments
{
    /// <summary>The corrective document a built document came from, found by its number, or null for an invoice.</summary>
    public static CorrectionNote? NoteOf(CompanyData data, EInvoiceDocument document) =>
        document.TypeCode == EInvoiceTypeCodes.Invoice ? null : CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number);

    public static CfdiKind KindOf(CompanyData data, EInvoiceDocument document)
    {
        if (document.TypeCode == EInvoiceTypeCodes.Invoice)
            return CfdiKind.Invoice;
        return NoteOf(data, document)?.Correction switch
        {
            CorrectionKind.CancelInFull or CorrectionKind.FixDetails => CfdiKind.Cancellation,
            CorrectionKind.ChargeMore => CfdiKind.DebitNote,
            CorrectionKind.CreditPart => CfdiKind.CreditNote,
            _ => document.TypeCode == EInvoiceTypeCodes.DebitNote ? CfdiKind.DebitNote : CfdiKind.CreditNote
        };
    }

    public static CfdiKind KindOf(CompanyData data, EInvoiceSubmission submission) =>
        submission.Kind == EInvoiceDocumentKind.PaymentComplement ? CfdiKind.PaymentComplement : KindOf(data, submission.Document);
}
