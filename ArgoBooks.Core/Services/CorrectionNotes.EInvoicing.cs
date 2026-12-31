using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>Corrective documents in an e-invoicing country: the four corrections the corrective window offers, figured from the lines before and after.</summary>
public static partial class CorrectionNotes
{
    /// <summary>The invoice's lines as its last issued correction left them, or as it was issued when it has none.</summary>
    public static List<LineItem> CurrentLines(CompanyData data, Invoice invoice) =>
        (For(data, invoice.Id)
            .Where(n => n.Status == CorrectionNoteStatus.Issued && n.After != null)
            .OrderBy(n => n.Date).ThenBy(n => n.CreatedAt)
            .LastOrDefault()?.After ?? invoice.LineItems)
        .Select(l => l.Clone()).ToList();

    /// <summary>A new corrective document against a locked invoice, its after lines a copy of the before lines (none when cancelling in full), dated <paramref name="date"/>.</summary>
    public static CorrectionNote StartCorrection(CompanyData data, Invoice invoice, EInvoiceCountry country, CorrectionKind kind, DateTime date)
    {
        var before = CurrentLines(data, invoice);
        var note = new CorrectionNote
        {
            Kind = CorrectionDocuments.NoteKind(country, kind),
            Correction = kind,
            Date = date.Date,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Reason = kind is CorrectionKind.ChargeMore ? GstNoteReason.PriceIncreased : GstNoteReason.Mistake,
            Before = before,
            After = kind == CorrectionKind.CancelInFull ? [] : before.Select(l => l.Clone()).ToList(),
            OriginalSystemId = SystemIdOf(invoice)
        };
        FigureCorrection(data, invoice, note);
        return note;
    }

    /// <summary>The id the tax system gave an invoice, which a corrective document cites.</summary>
    public static string? SystemIdOf(Invoice invoice) => invoice.EInvoice?.Ids is { } ids
        ? ids.KsefNumber ?? ids.NavTransactionId ?? ids.SdiIdentifier ?? ids.Mark ?? ids.AnafDownloadId ?? ids.FinaElectronicId
          ?? ids.Jir ?? ids.B2BrouterId ?? ids.Uuid
        : null;

    /// <summary>
    /// Works out a corrective document's lines, tax and total as the difference between its after and
    /// before lines. The amounts are kept positive, as a credit or debit note's are, and a credit in
    /// full of an invoice with no earlier corrections takes exactly what the invoice charged.
    /// </summary>
    public static void FigureCorrection(CompanyData data, Invoice invoice, CorrectionNote note, SalesTaxRulesService? rules = null)
    {
        var before = note.Before ?? [];
        // A country that fixes details by crediting the whole invoice and issuing a new one credits it in full here.
        var creditsAll = note.Correction == CorrectionKind.CancelInFull
                         || (note.Correction == CorrectionKind.FixDetails && note.Kind == DocumentKind.CreditNote);
        var after = creditsAll ? [] : note.After ?? [];
        var sign = note.Kind == DocumentKind.CreditNote ? -1m : 1m;

        var lines = new List<CorrectionNoteLine>();
        for (var i = 0; i < Math.Max(before.Count, after.Count); i++)
        {
            var was = i < before.Count ? before[i] : null;
            var now = i < after.Count ? after[i] : null;
            var line = now ?? was!;
            var change = new CorrectionNoteLine
            {
                LineIndex = i,
                Description = line.Description,
                ProductId = line.ProductId,
                TaxCodeId = line.TaxCodeId,
                Quantity = sign * ((now?.Quantity ?? 0m) - (was?.Quantity ?? 0m)),
                Taxable = sign * ((now?.Subtotal ?? 0m) - (was?.Subtotal ?? 0m))
            };
            if (change.Taxable != 0 || change.Quantity != 0)
                lines.Add(change);
        }
        note.Lines = lines;

        var firstCorrection = !For(data, invoice.Id).Any(n => n.Status == CorrectionNoteStatus.Issued && n.Id != note.Id);
        if (creditsAll && firstCorrection)
        {
            note.Tax = invoice.TaxAmount;
            note.TaxParts = invoice.TaxParts.Select(p => p.Clone()).ToList();
            note.Total = Math.Max(0m, invoice.Total - Math.Max(0m, invoice.SecurityDeposit));
            note.Taxable = note.Total - note.Tax;
            note.RoundOff = 0m;
            return;
        }

        var amount = lines.Sum(l => l.Taxable);
        if (InvoiceMath.HasTaxCodes(before.Concat(after).ToList()))
        {
            var catalog = new TaxCodeCatalog(data, rules ?? SalesTaxRulesService.Shared);
            var taxPoint = InvoiceParticulars.TaxPoint(invoice);
            var charges = lines.GroupBy(l => l.TaxCodeId)
                .Select(g => (Code: catalog.Resolve(g.Key, taxPoint), Amount: g.Sum(l => l.Taxable)))
                .Where(c => c.Code != null && c.Amount != 0)
                .Select(c => (c.Code!, c.Amount))
                .ToList();
            note.TaxParts = charges.Count == 0 ? [] : TaxPartMath.ComputeAll(charges, invoice.PricesIncludeTax);
            note.Tax = TaxPartMath.Tax(note.TaxParts);
        }
        else
        {
            note.TaxParts = [];
            note.Tax = invoice.PricesIncludeTax
                ? amount - amount / (1m + invoice.TaxRate / 100m)
                : InvoiceMath.Tax(amount, invoice.TaxRate, false);
            note.Tax = Math.Round(note.Tax, 2, MidpointRounding.AwayFromZero);
        }

        note.Taxable = invoice.PricesIncludeTax ? amount - note.Tax : amount;
        note.RoundOff = 0m;
        note.Total = note.Taxable + note.Tax;
    }
}
