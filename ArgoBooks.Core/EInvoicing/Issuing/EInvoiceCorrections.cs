using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>What issuing a corrective document did: the issue itself, the credit note payment or sale it booked, and the new invoice that follows it where the country asks for one.</summary>
public sealed record CorrectionIssued(EInvoiceIssue Issue, CorrectionNoteIssue? Books, Invoice? Replacement);

/// <summary>Corrective documents for invoices that went through e-invoicing, which the corrective window drafts and issues.</summary>
public static class EInvoiceCorrections
{
    /// <summary>Whether a corrective document can be made against the invoice: it went through e-invoicing and the tax system holds it or has its file.</summary>
    public static bool CanCorrect(Invoice invoice) =>
        invoice.EInvoice is { } record && (record.IsLocked || record.Status == EInvoiceStatus.Exported)
        && invoice.Status != InvoiceStatus.Cancelled;

    /// <summary>A new corrective document of <paramref name="kind"/> against the invoice, dated <paramref name="date"/>.</summary>
    public static CorrectionNote Start(CompanyData data, Invoice invoice, CorrectionKind kind, DateTime date) =>
        CorrectionNotes.StartCorrection(data, invoice, invoice.EInvoice!.Country, kind, date);

    /// <summary>Saves a corrective document as a draft. A draft takes no number, so none is lost when it is thrown away.</summary>
    public static void SaveDraft(CompanyData data, CorrectionNote note)
    {
        if (string.IsNullOrEmpty(note.Id))
            note.Id = "DRAFT-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        note.Status = CorrectionNoteStatus.Draft;
        note.UpdatedAt = DateTime.UtcNow;
        if (!CorrectionNotes.All(data).Contains(note))
            (data.CorrectionNotes ??= []).Add(note);
        data.MarkAsModified();
    }

    /// <summary>Throws away a draft corrective document, which never had a number.</summary>
    public static void DeleteDraft(CompanyData data, CorrectionNote note)
    {
        if (note.Status == CorrectionNoteStatus.Draft && note.Series == null)
            data.CorrectionNotes?.Remove(note);
    }

    /// <summary>
    /// Issues a corrective document: numbers, checks and writes it, books its credit note payment or its
    /// sale, queues it to send, and drafts the new invoice that follows it where the country fixes details
    /// that way. When the checks stop it, nothing is booked and the problems stay on the draft.
    /// </summary>
    public static CorrectionIssued Issue(CompanyData data, Invoice invoice, CorrectionNote note, SalesTaxRulesService? rules = null)
    {
        CorrectionNotes.FigureCorrection(data, invoice, note, rules);
        note.IrpfChange = Services.Spain.SpainCompany.IrpfChange(data, invoice, note);
        if (string.IsNullOrEmpty(note.Id))
            SaveDraft(data, note);

        var issue = EInvoiceIssuer.BeginCorrection(data, invoice, note)
                    ?? throw new InvalidOperationException("The invoice did not go through e-invoicing.");
        if (issue.Stopped)
        {
            issue.KeepProblems();
            return new CorrectionIssued(issue, null, null);
        }

        CorrectionNoteIssue? books = null;
        if (note.Total != 0)
        {
            books = CorrectionNotes.Issue(data, invoice, note);
        }
        else
        {
            if (!CorrectionNotes.All(data).Contains(note))
                (data.CorrectionNotes ??= []).Add(note);
            note.Status = CorrectionNoteStatus.Issued;
            note.UpdatedAt = DateTime.UtcNow;
        }
        note.SentAt ??= DateTime.UtcNow;
        issue.Complete();

        var kind = note.Correction ?? CorrectionKind.CreditPart;
        Invoice? replacement = null;
        if (CorrectionDocuments.For(issue.Country, kind).FollowedByNewInvoice)
        {
            replacement = Replacement(data, invoice, note, rules);
            note.ReplacementInvoiceId = replacement.Id;
        }
        data.MarkAsModified();
        return new CorrectionIssued(issue, books, replacement);
    }

    // A draft copy of the invoice with the corrected lines, which goes out under the next number when it is sent.
    private static Invoice Replacement(CompanyData data, Invoice invoice, CorrectionNote note, SalesTaxRulesService? rules)
    {
        var ids = new IdGenerator(data);
        var copy = JsonClone.Of(invoice);
        copy.Id = ids.NextInvoiceId(issueDate: note.Date);
        copy.InvoiceNumber = ids.NextInvoiceNumber();
        copy.Series = null;
        copy.EInvoice = null;
        copy.Status = InvoiceStatus.Draft;
        copy.StatusBeforePayment = null;
        copy.IssueDate = note.Date;
        copy.DueDate = note.Date.AddDays(Math.Max(0, (invoice.DueDate.Date - invoice.IssueDate.Date).Days));
        copy.LineItems = note.After?.Select(l => l.Clone()).ToList() ?? [];
        copy.History = [];
        copy.PortalUrl = null;
        copy.AmountPaid = 0;
        copy.AmountRefunded = 0;
        copy.AmountCredited = 0;
        copy.AmountWrittenOff = 0;
        copy.RecurringInvoiceId = null;
        copy.BankMatched = false;
        copy.BankMatchedDate = null;
        copy.BankMatchedLineId = null;
        copy.CreatedAt = DateTime.UtcNow;
        copy.UpdatedAt = DateTime.UtcNow;
        copy.EInvoiceDetails = invoice.EInvoiceDetails == null ? new InvoiceEInvoiceDetails() : JsonClone.Of(invoice.EInvoiceDetails);
        copy.EInvoiceDetails.PrecedingInvoiceId = invoice.Id;
        foreach (var line in copy.LineItems)
        {
            line.RentalRecordId = null;
            line.RevenueRecordId = null;
        }

        copy.Subtotal = InvoiceMath.Subtotal(copy.LineItems);
        var discount = InvoiceMath.Discount(copy.Subtotal, copy.DiscountAmount, copy.DiscountIsPercent);
        var fee = InvoiceMath.CustomFee(copy.Subtotal, copy.CustomFeeAmount, copy.CustomFeeIsPercent);
        var taxable = InvoiceMath.TaxableBase(copy.Subtotal, discount, fee, copy.ShippingAmount);
        copy.TaxAmount = InvoiceMath.Tax(taxable, copy.TaxRate, copy.TaxIsFixed);
        copy.Total = InvoiceMath.Total(taxable, copy.PricesIncludeTax ? 0m : copy.TaxAmount, copy.SecurityDeposit);
        InvoiceMath.RecomputeCodedTax(copy, new TaxCodeCatalog(data, rules));
        InvoiceTotalsService.Recalculate(copy, data.Payments);
        UsdConversion.Apply(data, copy, UsdConversion.CachedRate(copy.OriginalCurrency, copy.IssueDate));
        data.Invoices.Add(copy);
        return copy;
    }
}
