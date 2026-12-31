using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>Why a customer's invoices default to the PDF alone.</summary>
public enum GermanPdfReason
{
    /// <summary>The customer is a German business, so the default is an e-invoice.</summary>
    None,
    Consumer,
    Abroad,
    /// <summary>Up to EUR 250 in all, which § 33 UStDV allows on paper.</summary>
    SmallAmount
}

/// <summary>Which of the German formats an invoice is made in: ZUGFeRD, XRechnung UBL or CII, or the PDF alone.</summary>
public static class GermanFormats
{
    /// <summary>The largest total, tax included, that § 33 UStDV lets go as a plain invoice.</summary>
    public const decimal SmallInvoiceLimit = 250m;

    public static EInvoiceFormat ToRecord(GermanEInvoiceFormat format) => format switch
    {
        GermanEInvoiceFormat.Zugferd => EInvoiceFormat.Zugferd,
        GermanEInvoiceFormat.XRechnungUbl => EInvoiceFormat.XRechnungUbl,
        GermanEInvoiceFormat.XRechnungCii => EInvoiceFormat.XRechnungCii,
        _ => EInvoiceFormat.PdfOnly
    };

    public static GermanEInvoiceFormat? FromRecord(EInvoiceFormat format) => format switch
    {
        EInvoiceFormat.Zugferd => GermanEInvoiceFormat.Zugferd,
        EInvoiceFormat.XRechnungUbl => GermanEInvoiceFormat.XRechnungUbl,
        EInvoiceFormat.XRechnungCii => GermanEInvoiceFormat.XRechnungCii,
        EInvoiceFormat.PdfOnly => GermanEInvoiceFormat.PdfOnly,
        _ => null
    };

    public static bool IsEInvoice(GermanEInvoiceFormat format) => format != GermanEInvoiceFormat.PdfOnly;

    public static bool IsXRechnung(GermanEInvoiceFormat format) => format is GermanEInvoiceFormat.XRechnungUbl or GermanEInvoiceFormat.XRechnungCii;

    /// <summary>The name shown for a format; tax-system names stay as they are in every language.</summary>
    public static string Name(GermanEInvoiceFormat format) => format switch
    {
        GermanEInvoiceFormat.Zugferd => "ZUGFeRD PDF",
        GermanEInvoiceFormat.XRechnungUbl => "XRechnung (UBL)",
        GermanEInvoiceFormat.XRechnungCii => "XRechnung (CII)",
        _ => PdfOnlyName
    };

    // The texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string PdfOnlyName = "PDF only";

    /// <summary>Why the PDF alone is this customer's default, or None for a German business customer.</summary>
    public static GermanPdfReason PdfReason(CompanyData data, Customer? customer, decimal total, string? currency)
    {
        if (customer == null || CustomerKind.IsConsumer(customer))
            return GermanPdfReason.Consumer;
        if (!IsGerman(data, customer))
            return GermanPdfReason.Abroad;
        return IsSmall(total, currency) ? GermanPdfReason.SmallAmount : GermanPdfReason.None;
    }

    /// <summary>The format a customer gets when nobody chose one: the PDF alone for a consumer, a customer abroad or an invoice up to EUR 250, else the company's default.</summary>
    public static GermanEInvoiceFormat DefaultFor(CompanyData data, Customer? customer, decimal total, string? currency) =>
        PdfReason(data, customer, total, currency) == GermanPdfReason.None ? CompanyDefault(data) : GermanEInvoiceFormat.PdfOnly;

    /// <summary>The format the company picked for its German business customers, ZUGFeRD unless changed.</summary>
    public static GermanEInvoiceFormat CompanyDefault(CompanyData data)
    {
        var chosen = data.Settings.EInvoicing?.Germany?.DefaultFormat ?? GermanEInvoiceFormat.Zugferd;
        return chosen == GermanEInvoiceFormat.PdfOnly ? GermanEInvoiceFormat.Zugferd : chosen;
    }

    /// <summary>The format an invoice is made in: chosen for the invoice, else for the customer, else the default.</summary>
    public static GermanEInvoiceFormat For(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoiceDetails?.GermanFormat is { } onInvoice)
            return onInvoice;
        var customer = data.GetCustomer(invoice.CustomerId);
        return customer?.EInvoicing?.GermanFormat ?? DefaultFor(data, customer, invoice.Total, invoice.OriginalCurrency);
    }

    /// <summary>The default for this invoice's customer and amount, ignoring any choice already made.</summary>
    public static GermanEInvoiceFormat DefaultFor(CompanyData data, Invoice invoice) =>
        DefaultFor(data, data.GetCustomer(invoice.CustomerId), invoice.Total, invoice.OriginalCurrency);

    /// <summary>The format a built document is written in; a correction keeps the format its invoice was made in.</summary>
    public static GermanEInvoiceFormat For(CompanyData data, EInvoiceDocument document)
    {
        var germany = document.Country.Germany;
        if (document.IsCorrection && germany?.IssuedFormat is { } issued && FromRecord(issued) is { } kept)
            return kept;
        if (germany?.Format is { } chosen)
            return chosen;

        var buyer = document.Buyer;
        if (buyer.IsConsumer || string.IsNullOrWhiteSpace(buyer.Name))
            return GermanEInvoiceFormat.PdfOnly;
        if (!string.Equals(buyer.Address.CountryCode, "DE", StringComparison.OrdinalIgnoreCase))
            return GermanEInvoiceFormat.PdfOnly;
        return IsSmall(Math.Abs(document.Totals.TaxInclusive), document.Currency) ? GermanEInvoiceFormat.PdfOnly : CompanyDefault(data);
    }

    /// <summary>True for a customer established in Germany.</summary>
    public static bool IsGerman(CompanyData data, Customer customer) =>
        Countries.Find(InvoiceParticulars.CustomerCountry(data, customer))?.Code == "DE";

    /// <summary>True for a German business customer, the only kind German law requires an e-invoice for.</summary>
    public static bool IsGermanBusiness(CompanyData data, Customer? customer) =>
        customer != null && !CustomerKind.IsConsumer(customer) && IsGerman(data, customer);

    private static bool IsSmall(decimal total, string? currency) =>
        string.Equals(string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim(), "EUR", StringComparison.OrdinalIgnoreCase)
        && total <= SmallInvoiceLimit;

    internal static GermanyEInvoiceSettings Settings(CompanyData data) =>
        (GermanyEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Germany);
}
