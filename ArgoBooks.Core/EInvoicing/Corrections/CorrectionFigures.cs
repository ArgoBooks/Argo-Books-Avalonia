using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Corrections;

/// <summary>An amount before tax, its VAT, and the two together.</summary>
public sealed record CorrectionAmounts(decimal Net, decimal Vat, decimal Total)
{
    public static CorrectionAmounts operator +(CorrectionAmounts a, CorrectionAmounts b) => new(a.Net + b.Net, a.Vat + b.Vat, a.Total + b.Total);
}

/// <summary>What an invoice stands at before and after a corrective document, and the difference the document makes.</summary>
public sealed record CorrectionTotals(CorrectionAmounts Before, CorrectionAmounts After, CorrectionAmounts Difference);

/// <summary>The figures the corrective window shows beside the lines.</summary>
public static class CorrectionFigures
{
    /// <summary>The invoice as issued and moved by the earlier corrective documents, then by this one, whose own figures are the difference booked.</summary>
    public static CorrectionTotals For(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        var gross = invoice.Total - Math.Max(0m, invoice.SecurityDeposit);
        var before = new CorrectionAmounts(gross - invoice.TaxAmount, invoice.TaxAmount, gross);
        foreach (var earlier in CorrectionNotes.For(data, invoice.Id).Where(n => n.Status == CorrectionNoteStatus.Issued && n.Id != note.Id))
            before += Signed(earlier);

        var difference = Signed(note);
        return new CorrectionTotals(before, before + difference, difference);
    }

    /// <summary>The number the document takes when it is issued; a document already numbered, such as a rejected one sent again, keeps its own.</summary>
    public static string PeekNumber(CompanyData data, Invoice invoice, CorrectionNote note)
    {
        if (note.Series != null || invoice.EInvoice is not { } record)
            return note.Number;
        if (note.EInvoice == null && PeruChileNumbers.ForNote(data, invoice, note, note.Date) is { } own)
            return own;
        var place = invoice.EInvoiceDetails is { CroatiaPremises: { Length: > 0 } premises, CroatiaDevice: { Length: > 0 } device }
            ? new SeriesPlace(premises, device)
            : null;
        return new DocumentNumbering(data, record.Country).Peek(note.Kind, note.Date, place);
    }

    private static CorrectionAmounts Signed(CorrectionNote note)
    {
        var sign = note.Kind == DocumentKind.CreditNote ? -1m : 1m;
        return new CorrectionAmounts(sign * note.Taxable, sign * note.Tax, sign * note.Total);
    }
}
