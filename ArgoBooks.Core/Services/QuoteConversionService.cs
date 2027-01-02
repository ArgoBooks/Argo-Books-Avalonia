using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Turns an accepted quote into a draft invoice. This is the only place a quote reaches the books,
/// and it stops at a draft: no revenue row, no recurring schedule, no portal publish. Everything
/// that makes money real still happens when the user sends the invoice.
/// </summary>
public static class QuoteConversionService
{
    /// <summary>
    /// Builds the draft invoice for a quote without touching the company data beyond taking the
    /// next invoice id. The lines keep their codes and the tax is worked out at the invoice's date.
    /// </summary>
    public static Invoice BuildDraftInvoice(Quote quote, CompanyData companyData, DateTime? today = null, SalesTaxRulesService? rules = null)
    {
        var ids = new IdGenerator(companyData);
        var issueDate = (today ?? DateTime.Today).Date;
        var invoice = new Invoice
        {
            Id = ids.NextInvoiceId(issueDate: issueDate),
            InvoiceNumber = ids.NextInvoiceNumber(),
            Series = ids.LastInvoiceSeries,
            CustomerId = quote.CustomerId,
            IssueDate = issueDate,
            // The default a hand-written invoice gets, so a converted one isn't dated differently
            // from one typed out the same afternoon.
            DueDate = today == null ? DateTime.Now.AddMonths(1) : issueDate.AddMonths(1),
            LineItems = [.. quote.LineItems.Select(CopyLineItem)],
            Subtotal = quote.Subtotal,
            TaxRate = quote.TaxRate,
            TaxAmount = quote.TaxAmount,
            TaxIsFixed = quote.TaxIsFixed,
            TaxParts = [.. quote.TaxParts.Select(p => p.Clone())],
            PricesIncludeTax = quote.PricesIncludeTax,
            SupplyPlace = quote.SupplyPlace == null ? null : new SupplyPlace { Country = quote.SupplyPlace.Country, Region = quote.SupplyPlace.Region },
            CustomFeeLabel = quote.CustomFeeLabel,
            CustomFeeAmount = quote.CustomFeeAmount,
            CustomFeeIsPercent = quote.CustomFeeIsPercent,
            DiscountAmount = quote.DiscountAmount,
            DiscountIsPercent = quote.DiscountIsPercent,
            ShippingAmount = quote.ShippingAmount,
            Total = quote.Total,
            Balance = quote.Total,
            TemplateId = quote.TemplateId,
            Notes = quote.Notes,
            OriginalCurrency = quote.OriginalCurrency,
            Status = InvoiceStatus.Draft,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        InvoiceMath.RecomputeCodedTax(invoice, new TaxCodeCatalog(companyData, rules), quote.IssueDate);
        India.SalesTcs.Apply(companyData, invoice, rules);
        Philippines.BirWithholding.StampSale(companyData, invoice);
        invoice.Balance = invoice.Total - (invoice.BirCwt?.Tax ?? 0m);
        invoice.History.Add(new InvoiceHistoryEntry
        {
            Action = "Created",
            Details = $"Created from quote {quote.Id}",
            Timestamp = DateTime.UtcNow
        });
        return invoice;
    }

    /// <summary>
    /// Adds the draft invoice to the books and links the quote to it. Returns the new invoice, or
    /// null when the quote was already converted.
    /// </summary>
    public static Invoice? Convert(Quote quote, CompanyData companyData, DateTime? today = null, SalesTaxRulesService? rules = null)
    {
        if (quote.Status == QuoteStatus.Converted) return null;

        var invoice = BuildDraftInvoice(quote, companyData, today, rules);
        UsdConversion.Apply(companyData, invoice, UsdConversion.CachedRate(invoice.OriginalCurrency, invoice.IssueDate));
        companyData.Invoices.Add(invoice);

        quote.Status = QuoteStatus.Converted;
        quote.ConvertedInvoiceId = invoice.Id;
        quote.UpdatedAt = DateTime.UtcNow;
        quote.History.Add(new InvoiceHistoryEntry
        {
            Action = "Converted",
            Details = $"Converted to invoice {invoice.Id}",
            Timestamp = DateTime.UtcNow
        });

        return invoice;
    }

    /// <summary>
    /// A deep copy, so editing the invoice's lines later can't rewrite the quote the customer was
    /// shown. Stock and costing fields are left off: the quote never moved any.
    /// </summary>
    private static LineItem CopyLineItem(LineItem source) => new()
    {
        ProductId = source.ProductId,
        Description = source.Description,
        Quantity = source.Quantity,
        UnitPrice = source.UnitPrice,
        Unit = source.Unit,
        UnitCode = source.UnitCode,
        TaxRate = source.TaxRate,
        TaxCodeId = source.TaxCodeId,
        Discount = source.Discount
    };
}
