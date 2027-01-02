using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Building;

/// <summary>A line's VAT as an e-invoice carries it: the UNCL 5305 category, the rate, and why no VAT is charged when none is.</summary>
/// <param name="Rate">BT-152: null for a sale not subject to VAT, which carries no rate.</param>
/// <param name="Percent">The rate the price is worked back from when it includes tax.</param>
internal sealed record EInvoiceLineTax(string Category, decimal? Rate, decimal Percent, string? Reason, string? ReasonCode, string? CategoryName, string? TaxCodeId)
{
    /// <summary>Whether VAT is charged under the category, so it carries a rate and no exemption reason.</summary>
    public static bool Taxed(string category) => category is "S" or "Z" or "L" or "M" or "B";

    public static EInvoiceLineTax From(ResolvedTaxCode code, Details.TaxCodeEInvoice? block, string sellerCountry)
    {
        var (category, vatex) = block != null ? (block.Category.Trim(), block.Vatex) : Fallback(code);
        var rate = category is "S" or "L" or "M" or "B" ? code.Percent : category == EInvoiceVatCategories.OutOfScope ? (decimal?)null : 0m;
        if (category == EInvoiceVatCategories.Standard && rate == 0)
            category = EInvoiceVatCategories.Zero;

        string? reason = null;
        if (!Taxed(category))
        {
            reason = Trimmed(block?.VatexReason) ?? Trimmed(code.InvoiceNote) ?? DefaultReason(category);
            vatex ??= DefaultVatex(category);
        }
        else
        {
            // ZATCA wants its reason code on a zero-rated line too (BR-KSA-69), where EN 16931 allows none.
            vatex = category == EInvoiceVatCategories.Zero && Saudi.ZatcaVatex.Find(vatex) != null ? vatex : null;
        }

        var name = Trimmed(block?.HrCategoryName) is { } given ? (given.StartsWith("HR:", StringComparison.Ordinal) ? given : "HR:" + given)
            : sellerCountry == "HR" ? DefaultCroatianName(category, rate) : null;
        return new EInvoiceLineTax(category, rate, rate ?? 0m, reason, Trimmed(vatex), name, code.Id);
    }

    /// <summary>The category a code without an e-invoice block most likely means, from its treatment and its id.</summary>
    private static (string Category, string? Vatex) Fallback(ResolvedTaxCode code)
    {
        var id = code.Id.ToLowerInvariant();
        return code.Treatment switch
        {
            TaxTreatment.ZeroRated when id.Contains("eu-supply") || id.Contains("intra") => (EInvoiceVatCategories.IntraCommunity, "VATEX-EU-IC"),
            TaxTreatment.ZeroRated when id.Contains("export") => (EInvoiceVatCategories.Export, "VATEX-EU-G"),
            TaxTreatment.ZeroRated when id.Contains("reverse-charge") || id.Contains("services-abroad") => (EInvoiceVatCategories.ReverseCharge, "VATEX-EU-AE"),
            TaxTreatment.ZeroRated => (EInvoiceVatCategories.Zero, null),
            TaxTreatment.Exempt => (EInvoiceVatCategories.Exempt, null),
            TaxTreatment.ReverseCharge => (EInvoiceVatCategories.ReverseCharge, "VATEX-EU-AE"),
            TaxTreatment.OutOfScope when id.Contains("eu-") => (EInvoiceVatCategories.ReverseCharge, "VATEX-EU-AE"),
            TaxTreatment.OutOfScope => (EInvoiceVatCategories.OutOfScope, "VATEX-EU-O"),
            _ => (code.Percent > 0 ? EInvoiceVatCategories.Standard : EInvoiceVatCategories.Zero, null)
        };
    }

    private static string? DefaultReason(string category) => category switch
    {
        EInvoiceVatCategories.Exempt => "Exempt from VAT",
        EInvoiceVatCategories.ReverseCharge => "Reverse charge",
        EInvoiceVatCategories.IntraCommunity => "Intra-community supply",
        EInvoiceVatCategories.Export => "Export outside the EU",
        EInvoiceVatCategories.OutOfScope => "Not subject to VAT",
        _ => null
    };

    private static string? DefaultVatex(string category) => category switch
    {
        EInvoiceVatCategories.ReverseCharge => "VATEX-EU-AE",
        EInvoiceVatCategories.IntraCommunity => "VATEX-EU-IC",
        EInvoiceVatCategories.Export => "VATEX-EU-G",
        EInvoiceVatCategories.OutOfScope => "VATEX-EU-O",
        _ => null
    };

    /// <summary>The HR-CIUS category name, such as HR:PDV25 for the standard 25% rate.</summary>
    private static string DefaultCroatianName(string category, decimal? rate) =>
        category == EInvoiceVatCategories.Standard ? "HR:PDV" + decimal.Truncate(rate ?? 0m).ToString(System.Globalization.CultureInfo.InvariantCulture) : "HR:" + category;

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
