using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>
/// Which invoices the tax system holds, so they can't be edited, deleted or cancelled and every
/// change is a corrective document. Payments, reminders, notes and attachments still work on them.
/// </summary>
public static class EInvoiceLock
{
    /// <summary>True while the invoice is with the tax system or has been accepted by it.</summary>
    public static bool IsLocked(Invoice? invoice) => invoice?.EInvoice?.IsLocked == true;

    public static bool IsLocked(CorrectionNote? note) => note?.EInvoice?.IsLocked == true;

    /// <summary>True for an invoice the tax system rejected, which reopens for editing with the same number and date and goes again when saved.</summary>
    public static bool ReopensForEditing(Invoice? invoice) =>
        invoice?.EInvoice is { Status: EInvoiceStatus.Rejected } record && invoice.Series != null
        && !record.IsLocked && record.Problems.All(p => p.Source != EInvoiceProblemSource.Customer);

    /// <summary>True when a refund has to start with a credit note, because the invoice it refunds is locked and no credit note has been issued against it.</summary>
    public static bool RefundNeedsCreditNote(CompanyData data, Invoice? invoice) =>
        IsLocked(invoice)
        && !CorrectionNotes.All(data).Any(n => n.InvoiceId == invoice!.Id && n.Kind == DocumentKind.CreditNote && n.Status == CorrectionNoteStatus.Issued);

    /// <summary>
    /// Takes an issued invoice that the tax system doesn't hold out of the outbox, as cancelling it does,
    /// and returns what puts it back. Its record stays, marked as taken out.
    /// </summary>
    public static Action Withdraw(CompanyData data, Invoice invoice, DateTime now)
    {
        // A Spanish invoice's record is already on the chain, so it still goes and a cancellation record follows it.
        if (invoice.EInvoice is { Country: EInvoiceCountry.Spain, Format: EInvoiceFormat.Verifactu })
            return Spanish.VerifactuActions.Cancel(data, invoice, now);

        if (invoice.EInvoice is not { Status: EInvoiceStatus.WaitingToSend or EInvoiceStatus.Exported or EInvoiceStatus.Rejected } record)
            return () => { };

        var removed = data.EInvoiceOutbox?.Where(i => i.DocumentKind == EInvoiceDocumentKind.Invoice && i.DocumentId == invoice.Id).ToList() ?? [];
        foreach (var item in removed)
            data.EInvoiceOutbox!.Remove(item);
        var status = record.Status;
        var deadline = record.Deadline;
        record.Status = EInvoiceStatus.NotNeeded;
        record.Deadline = null;
        record.Log(now, EInvoiceResults.Withdrawn);
        var entry = record.History[^1];

        return () =>
        {
            record.Status = status;
            record.Deadline = deadline;
            record.History.Remove(entry);
            if (removed.Count > 0)
                (data.EInvoiceOutbox ??= []).AddRange(removed);
        };
    }
}
