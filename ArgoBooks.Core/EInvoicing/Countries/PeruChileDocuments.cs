using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing;

/// <summary>Finds the invoice, note and customer behind a Peruvian or Chilean document, which both modules need to write what the shared model doesn't carry.</summary>
public static class PeruChileDocuments
{
    /// <summary>The credit or debit note a corrective document was built from, or null for an invoice.</summary>
    public static CorrectionNote? NoteFor(CompanyData data, EInvoiceDocument document) =>
        document.IsCorrection ? CorrectionNotes.All(data).FirstOrDefault(n => n.Number == document.Number) : null;

    /// <summary>The invoice a document is, or for a note the invoice it corrects.</summary>
    public static Invoice? InvoiceFor(CompanyData data, EInvoiceDocument document) =>
        NoteFor(data, document) is { } note
            ? data.Invoices.FirstOrDefault(i => i.Id == note.InvoiceId)
            : data.Invoices.FirstOrDefault(i => i.InvoiceNumber == document.Number);

    public static Customer? CustomerFor(CompanyData data, EInvoiceDocument document)
    {
        var customerId = NoteFor(data, document)?.CustomerId ?? InvoiceFor(data, document)?.CustomerId;
        return customerId == null ? null : data.Customers.FirstOrDefault(c => c.Id == customerId);
    }

    /// <summary>The series a Peruvian number such as F001-482 is in.</summary>
    public static string SerieOf(string number) => number.LastIndexOf('-') is > 0 and var dash ? number[..dash] : number;
}
