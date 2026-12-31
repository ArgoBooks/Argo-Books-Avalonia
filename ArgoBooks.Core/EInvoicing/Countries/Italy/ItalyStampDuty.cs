using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>The EUR 2 imposta di bollo due on an invoice whose amounts without VAT come to more than EUR 77.47.</summary>
public static class ItalyStampDuty
{
    public const string LineName = "Imposta di bollo";
    public const decimal Amount = 2.00m;
    public const decimal Threshold = 77.47m;

    /// <summary>The tax code of the line that charges the duty on to the customer, which is outside the scope of VAT.</summary>
    public const string TaxCodeId = "IT:none";

    // The Natura codes the Agenzia delle Entrate counts towards the threshold: out of scope, exempt, and non-taxable sales other than exports and intra-EU supplies.
    private static readonly HashSet<string> Counted = ["N2.1", "N2.2", "N3.5", "N3.6", "N4"];

    public static bool IsStampLine(string? name) => string.Equals(name?.Trim(), LineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the document's lines without VAT, other than the duty line itself, pass the threshold.</summary>
    public static bool IsDue(EInvoiceDocument document) =>
        document.Lines.Where(l => !IsStampLine(l.Name) && (l.VatRate ?? 0m) == 0 && l.VatCategoryName is { } natura && Counted.Contains(natura))
            .Sum(l => l.NetAmount) > Threshold;

    /// <summary>Whether an invoice's lines without VAT pass the threshold, going by the Natura of each line's tax code.</summary>
    public static bool IsDue(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null) =>
        invoice.LineItems.Where(l => !IsStampLine(l.Description) && Counted.Contains(TaxCodeEInvoices.For(data, l.TaxCodeId, invoice.IssueDate, rules)?.ItalyNatura ?? string.Empty))
            .Sum(l => l.Subtotal) > Threshold;

    /// <summary>Adds the duty line to an Italian invoice when the duty is due and takes it off when it no longer is; true when the lines changed.</summary>
    public static bool Sync(CompanyData data, Invoice invoice, SalesTaxRulesService? rules = null)
    {
        var line = invoice.LineItems.FirstOrDefault(l => IsStampLine(l.Description));
        var due = IsDue(data, invoice, rules);
        if (due && line == null)
        {
            invoice.LineItems.Add(new LineItem { Description = LineName, Quantity = 1, UnitPrice = Amount, TaxCodeId = TaxCodeId });
            return true;
        }

        if (!due && line != null)
        {
            invoice.LineItems.Remove(line);
            return true;
        }

        return false;
    }
}
