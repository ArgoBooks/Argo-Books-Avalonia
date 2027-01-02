using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// The per-invoice arithmetic of docs/Calculations.md §4, in one place.
///
/// The form, the live preview, the saved invoice and the rendered HTML each used to carry their
/// own copy of the formula, and they drifted: a line floored at zero while the subtotal summed
/// from the raw figure, so a discount larger than its line printed 0.00 on the line and a negative
/// Subtotal and Total beneath it.
///
/// Nothing here can return a negative. A discount is worth at most the subtotal it is taken from,
/// and the taxable base floors at zero, so an invoice can be free but never owe the customer money.
/// Payment-derived totals (AmountPaid / Balance, §5) belong to <see cref="InvoiceTotalsService"/>.
/// </summary>
public static class InvoiceMath
{
    /// <summary>Sum of the line subtotals, each already quantity x price less its own discount.</summary>
    public static decimal Subtotal(IEnumerable<LineItem>? lineItems) =>
        lineItems?.Sum(li => li.Subtotal) ?? 0m;

    /// <summary>The invoice-level discount in money, capped at the subtotal it comes off.</summary>
    public static decimal Discount(decimal subtotal, decimal amount, bool isPercent)
    {
        var raw = isPercent ? subtotal * (amount / 100m) : amount;
        return Math.Clamp(raw, 0m, Math.Max(0m, subtotal));
    }

    /// <summary>The invoice-level custom fee in money.</summary>
    public static decimal CustomFee(decimal subtotal, decimal amount, bool isPercent) =>
        Math.Max(0m, isPercent ? subtotal * (amount / 100m) : amount);

    /// <summary>What tax is charged on: subtotal less the discount, plus the fee and shipping.</summary>
    public static decimal TaxableBase(decimal subtotal, decimal discount, decimal customFee, decimal shipping) =>
        Math.Max(0m, subtotal - discount + customFee + shipping);

    /// <summary>Tax on the taxable base, or the flat amount when the rate field holds one.</summary>
    public static decimal Tax(decimal taxableBase, decimal taxRate, bool taxIsFixed) =>
        Math.Max(0m, taxIsFixed ? taxRate : taxableBase * (taxRate / 100m));

    /// <summary>True when any line has a tax code, so the tax comes from <see cref="TaxParts"/> rather than the invoice's own rate through <see cref="Tax"/>.</summary>
    public static bool HasTaxCodes(IReadOnlyList<LineItem> lines) =>
        lines.Any(l => !string.IsNullOrEmpty(l.TaxCodeId));

    /// <summary>The tax per part from the lines' codes, each part rounded once per invoice; zero-rated, exempt and uncoded lines add none.</summary>
    public static List<RecordedTaxPart> TaxParts(IReadOnlyList<LineItem> lines, decimal discount, decimal customFee, decimal shipping,
        Func<string?, ResolvedTaxCode?> codeOf, bool pricesIncludeTax)
    {
        var subtotal = Subtotal(lines);
        var byCode = new Dictionary<string, (ResolvedTaxCode Code, decimal Amount)>();
        foreach (var line in lines)
        {
            if (string.IsNullOrEmpty(line.TaxCodeId) || codeOf(line.TaxCodeId) is not { } code)
                continue;

            // With nothing priced, the fee and shipping still need somewhere to go, so the lines share them evenly.
            var share = subtotal > 0 ? line.Subtotal / subtotal : 1m / lines.Count;
            var amount = TaxPartMath.Taxed(code, line.Subtotal + (customFee + shipping - discount) * share, [(line.Quantity, line.UnitPrice)]);
            byCode[code.Id] = (code, (byCode.TryGetValue(code.Id, out var held) ? held.Amount : 0m) + amount);
        }

        return TaxPartMath.ComputeAll(byCode.Values.ToList(), pricesIncludeTax);
    }

    /// <summary>Works a coded invoice's tax out again at its tax point's rates, as the editor does when the date changes; one with no code, or a code that no longer exists, keeps its tax, and one whose tax was typed over what its codes gave on <paramref name="pricedOn"/> keeps that tax with its parts scaled to it.</summary>
    public static void RecomputeCodedTax(Invoice invoice, TaxCodeCatalog catalog, DateTime? pricedOn = null)
    {
        var lines = invoice.LineItems;
        var taxPoint = InvoiceTemplates.InvoiceParticulars.TaxPoint(invoice);
        if (!HasTaxCodes(lines) || lines.Any(l => !string.IsNullOrEmpty(l.TaxCodeId) && catalog.Resolve(l.TaxCodeId, taxPoint) == null))
            return;

        var subtotal = Subtotal(lines);
        var discount = Discount(subtotal, invoice.DiscountAmount, invoice.DiscountIsPercent);
        var fee = CustomFee(subtotal, invoice.CustomFeeAmount, invoice.CustomFeeIsPercent);
        var taxableBase = TaxableBase(subtotal, discount, fee, invoice.ShippingAmount);
        var parts = TaxParts(lines, discount, fee, invoice.ShippingAmount, id => catalog.Resolve(id, taxPoint), invoice.PricesIncludeTax);

        // A copy follows its codes on its own date, unless the tax was typed over what the codes gave, as Duplicate does.
        if (pricedOn is { } before
            && (lines.Any(l => !string.IsNullOrEmpty(l.TaxCodeId) && catalog.Resolve(l.TaxCodeId, before) == null)
                || TaxPartMath.Tax(TaxParts(lines, discount, fee, invoice.ShippingAmount, id => catalog.Resolve(id, before), invoice.PricesIncludeTax)) != invoice.TaxAmount))
        {
            invoice.TaxParts = TaxPartMath.ScaleChargedTo(parts, invoice.TaxAmount);
            return;
        }

        var tax = TaxPartMath.Tax(parts);

        invoice.Subtotal = subtotal;
        invoice.TaxParts = parts;
        invoice.TaxAmount = tax;
        invoice.TaxIsFixed = false;
        invoice.TaxRate = CodedTaxRate(taxableBase, tax, invoice.PricesIncludeTax);
        invoice.Total = Total(taxableBase, invoice.PricesIncludeTax ? 0m : tax, invoice.SecurityDeposit) + (invoice.India?.TcsTotal ?? 0m);
    }

    /// <summary>The one rate a coded document stores for the places that read a single figure: its tax over its amount before tax, as a percent to three places.</summary>
    public static decimal CodedTaxRate(decimal taxableBase, decimal tax, bool pricesIncludeTax)
    {
        var beforeTax = pricesIncludeTax ? taxableBase - tax : taxableBase;
        return beforeTax <= 0 ? 0m : Math.Round(tax / beforeTax * 100m, 3, MidpointRounding.AwayFromZero);
    }

    /// <summary>The grand total: taxable base plus tax plus the untaxed security deposit.</summary>
    public static decimal Total(decimal taxableBase, decimal tax, decimal securityDeposit) =>
        Math.Max(0m, taxableBase + tax + Math.Max(0m, securityDeposit));
}
