using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>An issued invoice or corrective document that went through e-invoicing.</summary>
public sealed record EInvoiceDocumentRef(EInvoiceDocumentKind Kind, string DocumentId, string Number, EInvoiceRecord Record, DateTime IssuedOn);

/// <summary>Which documents need the owner: the ones the tax system or the customer refused, and the ones whose legal limit is a day away or past.</summary>
public static class EInvoiceAttention
{
    /// <summary>Whether the company issues through e-invoicing or has documents that went through it, which is when the Invoices page shows the tax system's column.</summary>
    public static bool Shows(CompanyData? data) =>
        data != null && EInvoiceCountries.For(data) is { } country
        && (data.Settings.EInvoicing?.For(country) is { Enabled: true } || data.Invoices.Any(i => i.EInvoice != null));

    /// <summary>Every issued document that has an e-invoicing record. Drafts stopped by Argo's own checks are left out, because the owner saw those problems when saving.</summary>
    public static IEnumerable<EInvoiceDocumentRef> Documents(CompanyData data)
    {
        foreach (var invoice in data.Invoices)
        {
            if (invoice.EInvoice is { } record && invoice.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled))
                yield return new EInvoiceDocumentRef(EInvoiceDocumentKind.Invoice, invoice.Id, invoice.InvoiceNumber, record, invoice.IssueDate);
        }
        foreach (var note in data.CorrectionNotes ?? [])
        {
            if (note.EInvoice is { } record && note.Status == CorrectionNoteStatus.Issued)
                yield return new EInvoiceDocumentRef(EInvoiceDocumentKind.CorrectionNote, note.Id, note.Number, record, note.Date);
        }
    }

    /// <summary>The documents the tax system refused, oldest first.</summary>
    public static List<EInvoiceDocumentRef> RejectedBySystem(CompanyData data) =>
        Documents(data).Where(d => d.Record.Status == EInvoiceStatus.Rejected).OrderBy(d => d.Record.DecidedAt ?? d.IssuedOn).ToList();

    /// <summary>The documents the customer refused, as Croatia, Greece and Slovakia allow, oldest first.</summary>
    public static List<EInvoiceDocumentRef> RejectedByCustomer(CompanyData data) =>
        Documents(data).Where(d => d.Record.Status == EInvoiceStatus.RejectedByCustomer).OrderBy(d => d.Record.DecidedAt ?? d.IssuedOn).ToList();

    /// <summary>The documents whose next legal limit is within a day of <paramref name="now"/> or already past, soonest first.</summary>
    public static List<EInvoiceDocumentRef> DeadlinesDue(CompanyData data, DateTime now) =>
        Documents(data)
            .Where(d => d.Record.Deadline is { } limit && now >= limit - EInvoiceDeadlines.WarnBefore
                        && d.Record.Status is EInvoiceStatus.WaitingToSend or EInvoiceStatus.Rejected or EInvoiceStatus.Exported)
            .OrderBy(d => d.Record.Deadline)
            .ToList();

    /// <summary>True when every problem on the record came from Argo's own checks, so the tax system never saw the document.</summary>
    public static bool StoppedByChecks(EInvoiceRecord record) =>
        record.Status == EInvoiceStatus.Rejected && record.Problems.Count > 0 && record.Problems.All(p => p.Source == EInvoiceProblemSource.Check);
}
