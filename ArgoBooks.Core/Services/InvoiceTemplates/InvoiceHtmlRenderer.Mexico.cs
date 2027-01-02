using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

public partial class InvoiceHtmlRenderer
{
    /// <summary>The name Mexico's value added tax goes by on its invoices.</summary>
    public const string MexicanTaxName = "IVA";

    /// <summary>The name of a Mexican tax number, which CFF article 29-A uses for both parties of a CFDI.</summary>
    public const string MexicanNumberName = "RFC";

    private static bool IsMexico(string? country) => EInvoiceCountries.FromName(country) == EInvoiceCountry.Mexico;

    /// <summary>The short name the company's tax goes by beside its tax line.</summary>
    private static string TaxName(string? country) =>
        IsMexico(country) ? MexicanTaxName : PeruChileTaxName(country) ?? TaxSystems.InvoiceLabel(TaxSystems.For(country));

    // A Mexican registration's number is the company's RFC, so it prints under that name rather than the SAT's.
    private List<string> RegistrationLines(CompanyData data)
    {
        var lines = SalesTaxRegistrations.NumberLines(data, _rules);
        var rfcs = SalesTaxRegistrations.Of(data).Where(r => IsMexico(r.Country) && !string.IsNullOrWhiteSpace(r.Number))
            .Select(r => r.Number!.Trim()).ToList();
        if (rfcs.Count == 0)
            return lines;
        return lines.Select(line => rfcs.FirstOrDefault(rfc => line.EndsWith(": " + rfc, StringComparison.Ordinal)) is { } rfc
            ? $"{MexicanNumberName}: {rfc}"
            : line).ToList();
    }
}
