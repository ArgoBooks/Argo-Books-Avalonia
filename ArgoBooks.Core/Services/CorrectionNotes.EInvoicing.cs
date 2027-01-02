using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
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
          ?? ids.Jir ?? ids.B2BrouterId ?? ids.Uuid ?? ids.Cufe ?? ids.FbrInvoiceNumber
        : null;

    /// <summary>Whether the note takes the whole invoice back: a cancellation in full, or a country that fixes details by crediting the invoice and issuing a new one.</summary>
    public static bool CreditsAll(CorrectionNote note) => note.Correction == CorrectionKind.CancelInFull
                                                          || (note.Correction == CorrectionKind.FixDetails && note.Kind == DocumentKind.CreditNote);

    /// <summary>The lines the books take the note's difference against: none for a note that takes the whole invoice back.</summary>
    public static List<LineItem> AfterOf(CorrectionNote note) => CreditsAll(note) ? [] : note.After ?? [];

    /// <summary>
    /// Works out a corrective document's lines, tax and total as the difference between its after and
    /// before lines. The amounts are kept positive, as a credit or debit note's are, and a credit in
    /// full of an invoice with no earlier corrections takes exactly what the invoice charged.
    /// </summary>
    public static void FigureCorrection(CompanyData data, Invoice invoice, CorrectionNote note, SalesTaxRulesService? rules = null)
    {
        var before = note.Before ?? [];
        var creditsAll = CreditsAll(note);
        var after = AfterOf(note);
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

        var moved = Moved(invoice, before, after, sign);
        var amount = lines.Sum(l => l.Taxable) + moved.Sum(m => m.Amount);
        if (InvoiceMath.HasTaxCodes(before.Concat(after).ToList()))
        {
            var catalog = new TaxCodeCatalog(data, rules ?? SalesTaxRulesService.Shared);
            var taxPoint = InvoiceParticulars.TaxPoint(invoice);
            var charges = lines.Select(l => (Id: l.TaxCodeId ?? string.Empty, Amount: l.Taxable)).Concat(moved)
                .GroupBy(c => c.Id)
                .Select(g => (Code: catalog.Resolve(g.Key.Length == 0 ? null : g.Key, taxPoint), Amount: g.Sum(c => c.Amount)))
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

    /// <summary>How the discount, fee and shipping each tax code carries change from the before lines to the after lines, signed as the note's lines are.</summary>
    private static List<(string Id, decimal Amount)> Moved(Invoice invoice, IReadOnlyList<LineItem> before, IReadOnlyList<LineItem> after, decimal sign)
    {
        var was = DocumentShares(invoice, before);
        var now = DocumentShares(invoice, after);
        return was.Keys.Union(now.Keys)
            .Select(id => (Id: id, Amount: sign * (now.GetValueOrDefault(id) - was.GetValueOrDefault(id))))
            .Where(m => m.Amount != 0)
            .ToList();
    }

    // Each amount is split over the codes by their lines' amounts and rounded as the e-invoice splits it, and lines with nothing left carry none.
    private static Dictionary<string, decimal> DocumentShares(Invoice invoice, IReadOnlyList<LineItem> lines)
    {
        var shares = new Dictionary<string, decimal>();
        if (lines.All(l => l.Subtotal == 0))
            return shares;

        var subtotal = InvoiceMath.Subtotal(lines);
        var codes = lines.GroupBy(l => l.TaxCodeId ?? string.Empty).Select(g => (Id: g.Key, Weight: g.Sum(l => l.Subtotal))).ToList();
        var weights = codes.Select(c => c.Weight).ToList();
        void Add(decimal amount, decimal sign)
        {
            if (amount <= 0)
                return;
            var split = EInvoiceCalculator.Split(amount, weights);
            for (var i = 0; i < codes.Count; i++)
                shares[codes[i].Id] = shares.GetValueOrDefault(codes[i].Id) + sign * split[i];
        }

        Add(InvoiceMath.Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent), -1m);
        Add(InvoiceMath.CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent), 1m);
        Add(Math.Max(0m, invoice.ShippingAmount), 1m);
        return shares;
    }
}
