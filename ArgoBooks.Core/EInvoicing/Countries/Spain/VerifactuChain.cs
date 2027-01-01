using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>A VERI*FACTU record with the document it is for and the amounts its fingerprint holds.</summary>
public sealed record VerifactuEntry(string Number, DateTime IssueDate, string CustomerId, decimal Tax, decimal Total, bool IsCorrection, EInvoiceRecord Record)
{
    public bool IsCancellation => Record.Ids.Cancellation;
}

/// <summary>The company's chain of VERI*FACTU records: each one carries the fingerprint of the one before it, in the order they were made.</summary>
public static class VerifactuChain
{
    /// <summary>Every record the company made, oldest first.</summary>
    public static IEnumerable<VerifactuEntry> Records(CompanyData data)
    {
        var entries = new List<VerifactuEntry>();
        foreach (var invoice in data.Invoices)
        {
            if (invoice.EInvoice is { Country: EInvoiceCountry.Spain } record)
                entries.Add(new VerifactuEntry(invoice.InvoiceNumber, invoice.IssueDate, invoice.CustomerId, invoice.TaxAmount, invoice.Total, false, record));
            if (invoice.Spain?.Cancellation is { } cancellation)
                entries.Add(new VerifactuEntry(invoice.InvoiceNumber, invoice.IssueDate, invoice.CustomerId, 0, 0, false, cancellation));
        }
        foreach (var note in data.CorrectionNotes ?? [])
        {
            if (note.EInvoice is not { Country: EInvoiceCountry.Spain } record)
                continue;
            var sign = note.Kind == DocumentKind.CreditNote ? -1 : 1;
            entries.Add(new VerifactuEntry(note.Number, note.Date, note.CustomerId, sign * note.Tax, sign * note.Total, true, record));
        }
        return entries.OrderBy(e => e.Record.IssuedAt ?? e.IssueDate);
    }

    /// <summary>The fingerprint the next record chains to, or null for the company's first record.</summary>
    public static string? LastHuella(CompanyData data) => Records(data).LastOrDefault()?.Record.Ids.Huella;

    /// <summary>The identifiers of a new invoice record: its fingerprint chained to the last one, its time and the QR code's address.</summary>
    public static EInvoiceIdentifiers Alta(string nif, string number, DateTime issueDate, string invoiceType, decimal cuotaTotal, decimal importeTotal,
        string? previousHuella, DateTime madeAt, EInvoiceEnvironment environment)
    {
        var time = Verifactu.RecordTime(madeAt);
        return new EInvoiceIdentifiers
        {
            Huella = Verifactu.AltaHuella(nif, number, issueDate, invoiceType, cuotaTotal, importeTotal, previousHuella, time),
            PreviousHuella = previousHuella,
            RecordTime = time,
            InvoiceType = invoiceType,
            QrUrl = Verifactu.QrUrl(nif, number, issueDate, importeTotal, environment)
        };
    }

    /// <summary>The identifiers of a cancellation record for an invoice issued by mistake, chained the same way.</summary>
    public static EInvoiceIdentifiers Anulacion(string nif, string number, DateTime issueDate, string? previousHuella, DateTime madeAt)
    {
        var time = Verifactu.RecordTime(madeAt);
        return new EInvoiceIdentifiers
        {
            Huella = Verifactu.AnulacionHuella(nif, number, issueDate, previousHuella, time),
            PreviousHuella = previousHuella,
            RecordTime = time,
            Cancellation = true
        };
    }

    /// <summary>True when every record's fingerprint is the one its own fields give, and each carries the fingerprint of the record before it.</summary>
    public static bool IsUnbroken(CompanyData data, string nif)
    {
        string? previous = null;
        foreach (var entry in Records(data))
        {
            var ids = entry.Record.Ids;
            if (ids.PreviousHuella != previous || ids.RecordTime == null)
                return false;
            var expected = ids.Cancellation
                ? Verifactu.AnulacionHuella(nif, entry.Number, entry.IssueDate, previous, ids.RecordTime)
                : Verifactu.AltaHuella(nif, entry.Number, entry.IssueDate, ids.InvoiceType ?? "F1", entry.Tax, entry.Total, previous, ids.RecordTime);
            if (expected != ids.Huella)
                return false;
            previous = ids.Huella;
        }
        return true;
    }
}
