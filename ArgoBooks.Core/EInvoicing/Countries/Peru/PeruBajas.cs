using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Voids a Peruvian comprobante with a comunicación de baja, which Nubefact sends to SUNAT and the outbox follows to SUNAT's answer.</summary>
public static class PeruBajas
{
    /// <summary>Whether SUNAT still takes a baja for the invoice: one it accepted, with none sent yet, within seven days of the day after it was issued.</summary>
    public static bool CanVoid(Invoice invoice, DateTime today) =>
        invoice.EInvoice is { Status: EInvoiceStatus.Accepted, Peru: { Baja: null } } record
        && today.Date <= PeruDeadlines.VoidBy(record.IssuedAt ?? invoice.IssueDate);

    /// <summary>Records the baja with the owner's reason and queues it for Nubefact, or returns false when the invoice can't take one.</summary>
    public static bool Request(CompanyData data, Invoice invoice, string reason, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(reason) || !CanVoid(invoice, now.ToLocalTime()) || invoice.EInvoice?.Peru is not { } track)
            return false;
        track.Baja = new PeruBaja { Reason = reason.Trim(), SentAt = now, State = PeruBajaState.Sent };
        (data.EInvoiceOutbox ??= []).Add(new EInvoiceOutboxItem
        {
            DocumentKind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Country = EInvoiceCountry.Peru, Action = EInvoiceOutboxAction.FollowUp,
            FollowUp = NubefactRoute.BajaFollowUp, CreatedAt = now, NextAttemptAt = now
        });
        data.MarkAsModified();
        return true;
    }

    /// <summary>The invoices SUNAT voided with a baja that are still open in the books.</summary>
    public static IEnumerable<Invoice> VoidedButOpen(CompanyData data) =>
        data.Invoices.Where(i => i.EInvoice?.Peru?.Baja?.State == PeruBajaState.Accepted && i.Status != InvoiceStatus.Cancelled);
}
