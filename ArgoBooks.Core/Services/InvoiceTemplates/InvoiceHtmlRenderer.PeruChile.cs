using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.InvoiceTemplates;

public partial class InvoiceHtmlRenderer
{
    /// <summary>The name of the company's tax on its invoices where it isn't called VAT: Peru's IGV and Chile's IVA.</summary>
    private static string? PeruChileTaxName(string? country) => EInvoiceCountries.FromName(country) switch
    {
        EInvoiceCountry.Peru => "IGV",
        EInvoiceCountry.Chile => "IVA",
        _ => null
    };

    /// <summary>The law's name for the comprobante or DTE an invoice is issued as, in the template heading's case, or null when e-invoicing in Peru or Chile is off.</summary>
    private static string? PeruChileTitle(CompanyData data, Invoice invoice, string templateHeading)
    {
        var name = EInvoiceCountries.For(data) switch
        {
            EInvoiceCountry.Peru => PeruDocuments.Name(invoice.EInvoiceDetails?.Peru?.Type ?? PeruDocumentType.Factura),
            EInvoiceCountry.Chile => DteTypes.Name(invoice.EInvoiceDetails?.Chile?.DteType ?? DteTypes.Factura),
            _ => null
        };
        var heading = templateHeading.Trim();
        return name != null && heading.Length > 0 && heading == heading.ToUpperInvariant()
            ? name.ToUpper(CultureInfo.GetCultureInfo("es"))
            : name;
    }

    /// <summary>The name of a Peruvian buyer's identity document, RUC or DNI, or "RUT" for a Chilean buyer.</summary>
    private static string? PeruChileNumberWord(string? country, Customer customer) => EInvoiceCountries.FromName(country) switch
    {
        EInvoiceCountry.Peru => PeruDocuments.IdentityName(customer.EInvoicing?.PeruIdentityType
                                                           ?? (PeruIds.IsRuc(customer.TaxNumber) ? PeruDocuments.Ruc : PeruDocuments.Dni)),
        EInvoiceCountry.Chile => "RUT",
        _ => null
    };
}
